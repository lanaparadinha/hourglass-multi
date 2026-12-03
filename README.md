# Hourglass Multi

Timer para Windows inspirado no [Hourglass](https://github.com/dziemborowicz/hourglass), mas com **vários contadores na mesma janela**, cada um podendo rodar ao mesmo tempo.

## Compilar

Não precisa instalar nada: usa o compilador C# que já vem no Windows (.NET Framework 4.x).

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Gera `bin\Hourglass.exe` (um único arquivo, pode copiar para qualquer lugar).

## Uso

- Digite o tempo no campo grande e aperte **Enter** (ou clique em **Start**).
- Clique no título ("Click to add title") para dar nome ao contador.
- **+ New timer** (ou `Ctrl+N`) adiciona outro contador; o **×** remove.
- **Start all / Pause all / Stop all** agem em todos de uma vez.
- Quando expira: o card pisca em vermelho, toca um som, a barra de tarefas pisca e aparece uma notificação. Clique no card para silenciar.
- Clicar no campo de tempo de um contador rodando permite digitar um novo tempo e apertar Enter para reiniciar.
- Menu **⋯**: sempre no topo, som, repetir som, notificação, remover contadores parados.
- Contadores, estados (inclusive rodando/pausado) e posição da janela são salvos em `%APPDATA%\HourglassMulti\timers.txt` e restaurados ao reabrir.

### Formatos de tempo aceitos

| Entrada | Resultado |
|---|---|
| `90 seconds`, `30 seg` | segundos |
| `5 min`, `10 minutos`, `25` (número sozinho = minutos) | minutos |
| `1h30m`, `2 hours 15 minutes`, `2 horas e 5 min` | combinados |
| `1:30` / `1:00:00` | m:ss / h:mm:ss |
| `until 17:30`, `até 5pm`, `at 9:15am` | até um horário |

## Estrutura

- `src/TimeParser.cs` — interpreta e formata os tempos
- `src/TimerCard.cs` — um contador (card) com Start/Pause/Resume/Stop/Restart
- `src/MainForm.cs` — janela com a lista de cards, alarme, notificação e persistência
- `src/Program.cs` — entrada, DPI, ícone, som gerado em memória
