# tatsu

Jogo de vasas em duplas, feito com [Pamella](https://github.com/trevisharp/pamella).

```bash
dotnet run                      # abre o jogo: você contra 3 bots
dotnet run -- --simulate 2000   # só bots nas 4 variantes, conferindo as regras
```

## Organização

- `Game/`: motor puro. `GameState` tem `LegalMoves()`, `Apply(move)`, `Clone()` e `ViewFor(seat)`.
- `Players/`: `IBot` recebe só a informação visível ao assento (`PlayerView`) e as jogadas legais.
- `AI/`: estado em bits (`FastState`, com `Apply`/`Undo`), busca, avaliações, torneio e ELO.
- `UI/`: views em Pamella. `Match` conduz o ritmo da partida e `Brush` reúne os shaders.

## IA

Use `dotnet run -c Release` para torneios. Sem janela: `dotnet run -c Release -- --tournament 1400 4 8 1`
(partidas, profundidade, mundos e variante de 0 a 4).

- **Busca**: expectiminimax. O acaso é a distribuição oculta: a raiz faz a média sobre mundos sorteados
  que respeitam as cores visíveis (com poda Star1) e cada mundo usa alpha-beta. Dentro de um mundo todos
  veem tudo, então a busca não valoriza esconder ou descobrir informação.
- **Velocidade**: na partida a raiz é dividida entre threads; no torneio cada thread joga uma partida.
  A tabela de transposição (Zobrist) só entra em "clã ou pedir" com profundidade 9 ou mais, onde compensa.
  `--bench 6 8 10` mede tudo isso.
- **Avaliações**: Placar, Potencial e Estrategista, em ordem crescente de força.
- **ELO**: máxima verossimilhança sobre todos os confrontos, separado por variante. Cada distribuição é
  jogada duas vezes com os lados trocados.
- **Dados**: `%AppData%/Tatsu/modelos.json`, salvo ao criar ou apagar modelos e ao fim de cada torneio.

## Interpretações das regras

- A vasa sempre se completa com 4 cartas, mesmo com fusão; o acúmulo pode passar de 8 cartas.
- Cartas 0 são os multiplicadores (×1, ×2, ×3) e valem 0 pontos simples; fusões também valem 0.
- Ao pedir, o solicitado pode ser qualquer jogador com carta do seu clã, não pode recusar e escolhe qual jogar.
  A carta conta como jogada na vez de quem pediu, inclusive para desempate e para iniciar a próxima vasa.
- Em "quem venceu", inicia quem jogou a carta vencedora, mesmo que a cor dê a vasa aos rivais.
  Com mais de uma fusão, inicia quem jogou a primeira.
- O primeiro a jogar é sorteado.
