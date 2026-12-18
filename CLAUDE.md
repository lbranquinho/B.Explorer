# B.Explorer

Gerenciador de arquivos para Windows 10 e 11. C# 5, .NET Framework 4.8, compilado com o `csc.exe` que vem no Windows,
x64, sem dependências externas. Idioma do projeto: português (código em inglês, textos e commits em português).

## Comandos

- `cmd /c .\build.cmd test`: compila e roda os testes. Só está bom se terminar com `ALL PASS (N)`.
- Um teste só: `bin\B.Explorer.Tests.exe Nome_Exato` (vários nomes separados por espaço). Nome errado sai com código 2.
- `cmd /c .\build.cmd check`: só compila tudo, sem rodar testes. O hook do Claude Code roda isso a cada edição em `.cs`.
- `cmd /c .\build.cmd dev` (com `/define:DEV`), `build.cmd setup` (instalador), `build.cmd bench`.
- Alguns testes usam a Lixeira real e `subst`.

## Regras que não se negociam

- `src/Core` (namespace `B.Explorer.Core`) não usa WinForms nem System.Drawing. O alvo de testes compila o Core sem
  essas referências, então a quebra aparece como erro de compilação.
- Constantes de ajuste (tempos, tamanhos, limites) ficam só em `src/Core/Tuning.cs`.
- Mover apaga a origem só depois da cópia completa e verificada.
- Excluir vai para a Lixeira.
- Erro num item não para o job.
- O dono executa operações sem diálogo de confirmação (existe desfazer), então perda de dados é bug crítico. Mudanças
  em copiar, mover, excluir, desfazer, fila ou conflitos passam pelo subagente `guardiao-dos-dados`.
- Fontes `.cs`, `.cmd` e `.ps1` usam CRLF (ver `.gitattributes`).

## Publicação

O repositório no GitHub é público. Só a branch limpa `publico` sobe; o histórico de trabalho fica no PC. Não fazer
push de outra branch, nem com `--force`. Um hook bloqueia isso.

Detalhes de cada função, limites e medidas: `docs/DETALHES.md`.
