using System.Collections.Concurrent;

namespace Tatsu.AI;

public enum Bound { Exact = 1, Lower, Upper }

/// <summary>
/// Tabela de transposição dividida entre threads sem travas: a chave é guardada em XOR com o dado,
/// então uma escrita rasgada por outra thread não confere na leitura e vira só uma falta.
/// </summary>
public sealed class TranspositionTable(int bits)
{
    static readonly ConcurrentBag<TranspositionTable> pool = [];

    /// <summary>Uma tabela de 16 MB, reaproveitada: só existem tantas quantas buscas simultâneas.</summary>
    public static TranspositionTable Rent() => pool.TryTake(out var table) ? table : new(20);

    public static void Return(TranspositionTable table) => pool.Add(table);

    struct Entry
    {
        public ulong Check, Data;
    }

    readonly Entry[] entries = new Entry[1 << bits];
    readonly ulong mask = (1ul << bits) - 1;

    public bool TryGet(ulong key, int depth, out float value, out Bound bound)
        => TryGet(key, depth, out value, out bound, out _);

    /// <summary>A jogada vale para ordenar em qualquer profundidade; 31 é nenhuma.</summary>
    public bool TryGet(ulong key, int depth, out float value, out Bound bound, out int move)
    {
        ref var entry = ref entries[key & mask];
        var data = Volatile.Read(ref entry.Data);
        var check = Volatile.Read(ref entry.Check);
        value = BitConverter.Int32BitsToSingle((int)(uint)data);
        bound = (Bound)(data >> 32 & 255);
        var match = (check ^ data) == key && bound != 0;
        move = match ? (int)(data >> 48 & 31) : 31;
        return match && (int)(data >> 40 & 255) == depth;
    }

    public void Set(ulong key, int depth, float value, Bound bound, int move = 31)
    {
        var data = (uint)BitConverter.SingleToInt32Bits(value) | (ulong)bound << 32 | (ulong)depth << 40
            | (ulong)move << 48;
        ref var entry = ref entries[key & mask];
        Volatile.Write(ref entry.Data, data);
        Volatile.Write(ref entry.Check, key ^ data);
    }
}
