# tatsu

Jogo de vasas em duplas, feito com [Pamella](https://github.com/trevisharp/pamella).

```bash
dotnet run                      # abre o jogo: você contra 3 bots
dotnet run -- --simulate 2000   # só bots nas 4 variantes, conferindo as regras
```

## Organização

- `Game/`: motor puro. `GameState` tem `LegalMoves()`, `Apply(move)`, `Clone()` e `ViewFor(seat)`.
- `Players/`: `IBot` recebe só a informação visível ao assento (`PlayerView`) e as jogadas legais.
- `UI/`: views em Pamella. `Match` conduz o ritmo da partida e `Brush` reúne os shaders.

## Interpretações das regras

- A vasa sempre se completa com 4 cartas, mesmo com fusão; o acúmulo pode passar de 8 cartas.
- Cartas 0 são os multiplicadores (×1, ×2, ×3) e valem 0 pontos simples; fusões também valem 0.
- Ao pedir, o solicitado pode ser qualquer jogador com carta do seu clã, não pode recusar e escolhe qual jogar.
  A carta conta como jogada na vez de quem pediu, inclusive para desempate e para iniciar a próxima vasa.
- Em "quem venceu", inicia quem jogou a carta vencedora, mesmo que a cor dê a vasa aos rivais.
  Com mais de uma fusão, inicia quem jogou a primeira.
- O primeiro a jogar é sorteado.
