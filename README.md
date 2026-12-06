# tatsu

Jogo de vasas em duplas, feito com [Pamella](https://github.com/trevisharp/pamella).

```bash
dotnet run                      # abre o jogo em "sua mão · inicia quem venceu ou jogou a fusão"
dotnet run -- --variantes       # as 4 variantes, a escolha do clã e o Modo IA na tela
dotnet run -- --simulate 2000   # só bots nas 4 variantes, conferindo as regras e a IA
```

A tela inicial escolhe o bot de cada assento entre os modelos salvos, do maior ELO ao menor. Para
medir modelos sem abrir nada e salvá-los para o jogo:

```bash
dotnet run -c Release -- --rate --jogos 3000 Random Strategist-6-8 Master-8-3-5-12-5
```

Modelos: `Avaliação-profundidade-mundos` (Score, Potential, Strategist), `Expectation-prof-largura-opções-ms`
e `Master-prof-pontas-meio-final[-opções]`. `--arquivo caminho` grava em outro arquivo e `--variante 1-4`
mede outra variante.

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

## Modelo Mestre

Feito para "sua mão" (`AI/MasterState.cs`, `AI/MasterSearch.cs`):

- **Estado**: poucos inteiros. Cartas não jogadas e minha mão (28 bits cada), 4 bits por jogador e clã
  com quantas cartas daquele clã ele tem, 8 bits por posição da mesa, pontos e multiplicadores por clã,
  e o que a mesa dá a quem vencer (com o acumulado das fusões), a carta que faz a mesa e quem a jogou.
  A chave Zobrist é atualizada a cada jogada e alimenta a tabela de transposição.
- **Incerteza**: um oculto pode ter qualquer carta não jogada das cores que ainda tem. Na versão da
  especificação o rival joga a melhor delas e o parceiro tem as piores que poderia ter, jogando a melhor.
  A opção 5 (`WeightedRivals | WeightedPartner`) pondera cada carta pela chance de o jogador tê-la.
- **Ordem**: cada carta recebe uma nota pela posição na mesa, pelo valor da mesa, por quem a está fazendo
  e pela força futura (cartas fortes de cada time menos as fusões em jogo). Pontas consideram 3 cartas,
  o meio 5.
- **Profundidade**: até o fim de uma vasa dentro de 8 cartas; com 12 cartas restantes, até o fim do jogo.
- **Avaliação**: pontos e multiplicadores em jogo divididos pelas vasas restantes, cada time levando a
  parte das vasas decididas (vasas menos fusões em jogo) proporcional às suas cartas fortes. Cartas fortes
  do rival na minha mão não contam: eu escolho quando entram.

ELO em "sua mão · quem venceu", 3000 partidas (±24):

| Modelo | ELO | ms/jogada |
|---|---|---|
| Mestre 8 · 3/5 · final 12 · ponderado | 1550 | 10 |
| Mestre 8 · 3/4 · final 10 · ponderado | 1542 | 5 |
| Expectativa · 5 ms · ponderada | 1519 | 5 |
| Estrategista · prof. 6 · 8 mundos | 1503 | 5 |
| Mestre 8 · 3/5 · final 12 (especificação) | 1447 | 0,7 |
| Aleatório | 983 | 0 |

## Redes e liga das estrelas

A rede (`AI/Neural.cs`) prevê se o time de quem começa a vasa vence. Ela só vê o que é público: as
cartas que ainda não saíram, quantas de cada cor cada jogador tem, placar, acumulado das fusões, vasa e
quem começa (as cores são trocadas para o time de quem começa ser sempre o dourado). A primeira camada
é esparsa, como no NNUE: só as linhas ativas são somadas. O bot sorteia mundos coerentes com as cores,
faz minimax até o fim da vasa atual (ou de 2 vasas) e usa a rede em cada fronteira de vasa.

```bash
dotnet run -c Release -- --dataset 40000 resultados/redes/g.bin Master-8-3-5-12-5 Strategist-6-8
dotnet run -c Release -- --train nome 128 64 14 resultados/redes/g.bin    # grava Redes/nome.bin
dotnet run -c Release -- --liga 5                                          # mais gerações da liga
dotnet run -c Release -- --estrelas modelos...                             # nomeia e publica no jogo
```

Modelo com rede: `Neural-rede-mundos-vasas`. A liga (`Redes/liga.json`, ELO em `Redes/liga-elo.json`)
gera um dataset com os modelos ativos, treina uma rede com os 3 datasets mais recentes, mede tudo e, com
mais de 6 ativos, aposenta o mais fraco. `Redes/estrelas.json` acompanha o jogo: um arquivo de modelos
novo já vem com eles.

## Interpretações das regras

- A vasa sempre se completa com 4 cartas, mesmo com fusão; o acúmulo pode passar de 8 cartas.
- Cartas 0 são os multiplicadores (×1, ×2, ×3) e valem 0 pontos simples; fusões também valem 0.
- Ao pedir, o solicitado pode ser qualquer jogador com carta do seu clã, não pode recusar e escolhe qual jogar.
  A carta conta como jogada na vez de quem pediu, inclusive para desempate e para iniciar a próxima vasa.
- Em "quem venceu", inicia quem jogou a carta vencedora, mesmo que a cor dê a vasa aos rivais.
  Com mais de uma fusão, inicia quem jogou a primeira.
- O primeiro a jogar é sorteado.
