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
    {
        ref var entry = ref entries[key & mask];
        var data = Volatile.Read(ref entry.Data);
        var check = Volatile.Read(ref entry.Check);
        value = BitConverter.Int32BitsToSingle((int)(uint)data);
        bound = (Bound)(data >> 32 & 255);
        return (check ^ data) == key && bound != 0 && (int)(data >> 40 & 255) == depth;
    }

    public void Set(ulong key, int depth, float value, Bound bound)
    {
        var data = (uint)BitConverter.SingleToInt32Bits(value) | (ulong)bound << 32 | (ulong)depth << 40;
        ref var entry = ref entries[key & mask];
        Volatile.Write(ref entry.Data, data);
        Volatile.Write(ref entry.Check, key ^ data);
    }
}
