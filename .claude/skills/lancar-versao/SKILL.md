---
name: lancar-versao
description: Prepara um release do B.Explorer (versão, testes, instalador, notas) e para antes de publicar.
disable-model-invocation: true
---
Argumento: a versão nova, por exemplo `0.3.0`.

1. Confirme que está na branch `publico` e sem mudanças pendentes (`git status`).
2. Atualize `AssemblyVersion` e `AssemblyFileVersion` em `src/App/AssemblyInfo.cs` para `X.Y.Z.0`.
3. Rode `cmd /c .\build.cmd test`. Sem `ALL PASS (N)`, pare e mostre as falhas.
4. Rode `cmd /c .\build.cmd setup` e confira que `bin\B.Explorer.Setup.exe` existe. Anote o tamanho.
5. Escreva as notas em português a partir de `git log <última tag>..HEAD`, em três grupos: Novidades, Correções,
   Desempenho. Termine com o número de testes.
6. Liste o que mudou na interface e pergunte se os prints de `docs/imagens` precisam ser refeitos.
7. PARE. Mostre ao Leandro a versão, as notas, o tamanho do instalador e os comandos exatos de commit, tag, push e
   `gh release create` que faria. Só execute depois do "pode". O push da tag é bloqueado pelo hook
   `guarda-push`: entregue esse comando para o Leandro rodar.
