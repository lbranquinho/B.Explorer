# B.Explorer

Gerenciador de arquivos para Windows 10 e 11, feito para substituir o Explorador de Arquivos no dia a dia. Ele mostra
duas pastas lado a lado e copia numa fila própria: a janela continua livre enquanto a cópia roda, os conflitos ficam
para decidir no fim e quase tudo se desfaz com `Ctrl+Z`.

![Janela principal com dois painéis e abas](docs/imagens/dois-paineis.png)

As imagens deste guia foram tiradas do programa rodando, com pastas e arquivos de exemplo.

**Sumário:** [Instalar](#instalar) · [Conhecendo a janela](#conhecendo-a-janela) · [Navegar](#navegar-entre-pastas) ·
[Abas](#abas) · [Copiar e mover](#copiar-e-mover) · [Fila de cópia](#a-fila-de-cópia) ·
[Conflitos](#quando-o-arquivo-já-existe) · [Renomear, criar e excluir](#renomear-criar-e-excluir) ·
[Renomear em lote](#renomear-em-lote) · [Busca](#busca) · [Espiada](#espiada) · [Miniaturas](#miniaturas) ·
[Tamanho das pastas](#tamanho-das-pastas) · [ZIP](#zip) · [Comparar pastas](#comparar-pastas) ·
[Favoritos](#favoritos) · [Celulares](#celulares) · [Mais recursos](#mais-recursos) · [Atalhos](#atalhos) ·
[Compilar](#compilar)

## Instalar

1. Baixe o `B.Explorer.Setup.exe` na página de [versões (Releases)](https://github.com/lbranquinho/B.Explorer/releases).
2. Abra o arquivo. A instalação é só para o seu usuário e não pede senha de administrador.
3. O B.Explorer aparece no menu Iniciar.

Para atualizar, rode um instalador mais novo por cima. Para desinstalar, use **Configurações > Aplicativos instalados**.

O instalador não é assinado, então o Windows pode mostrar o aviso do SmartScreen. Nesse caso, clique em
**Mais informações > Executar assim mesmo**.

## Conhecendo a janela

- **Barra de cima:** botões para copiar, mover, renomear, criar pasta e excluir; depois **Classificar**,
  **Visualizar** e **Mais comandos** (`…`). No canto direito ficam os favoritos (estrela) e a troca de tema (sol/lua).
- **Barra lateral:** seus favoritos e as unidades do computador, com o espaço livre de cada uma.
- **Dois painéis:** cada um mostra uma pasta. O painel ativo tem a borda azul. Clique num painel, ou aperte `Tab`, para
  trocar de lado.
- **Linha de baixo:** quantos itens há, quantos estão selecionados e o espaço livre.

## Navegar entre pastas

- `Enter` ou duplo clique abre a pasta ou o arquivo.
- `Backspace` sobe uma pasta. `Alt+←` e `Alt+→` voltam e avançam.
- Clique numa parte da barra de endereço para ir direto até ela. `Ctrl+L` deixa digitar o caminho.
- **Comece a digitar** na lista para filtrar: só ficam os itens com aquele texto no nome. `Esc` limpa o filtro.
- Clique no título de uma coluna (Nome, Tamanho, Data, Tipo) para ordenar.
- `Ctrl+R` atualiza a pasta. `Ctrl+H` mostra ou esconde os itens ocultos.

## Abas

Cada painel tem as suas abas, como num navegador.

- `Ctrl+T` abre uma aba nova, `Ctrl+W` fecha e `Ctrl+Tab` passa para a próxima.
- `Ctrl+Shift+T` reabre a última aba fechada.
- Arraste uma aba para mudar a ordem, ou para o outro painel para levá-la até lá.
- As abas abertas voltam quando você abre o programa de novo.

## Copiar e mover

1. Selecione os itens num painel.
2. Abra a pasta de destino no outro painel.
3. Aperte `F5` para **copiar** ou `F6` para **mover**.

Também funciona arrastar com o mouse e usar `Ctrl+C`, `Ctrl+X` e `Ctrl+V`, como no Explorador.

Para escolher o que fazer antes de começar, use `Shift+F5` (ou `Shift+F6`). Dá para mudar o destino, decidir o que
acontece com arquivos que já existem e pedir para **conferir depois de copiar** (o programa relê o que gravou e
compara com o original).

![Janela de copiar com opções](docs/imagens/copiar-com-opcoes.png)

Arquivos iguais aos que já estão no destino (mesmo tamanho e data) são pulados. Assim, copiar de novo a mesma pasta
leva só o que é novo.

## A fila de cópia

Cada cópia entra numa fila que aparece embaixo da janela, com a velocidade, o tempo que falta e os botões de **pausar**
e **cancelar**. Enquanto isso, você continua navegando e trabalhando normalmente.

![Cópia de uma pasta de vídeos em andamento na fila](docs/imagens/fila-copia.png)

- Nenhum arquivo fica pela metade: cada um é gravado com um nome temporário e só ganha o nome final quando termina.
- Se um pen drive ou disco sair no meio, a cópia espera ele voltar e continua de onde parou.
- Se faltar espaço, a cópia pausa e avisa.
- Fechar a janela com cópia rodando oferece **Continuar em segundo plano**: a janela some, um ícone perto do relógio
  mostra o andamento, e o programa avisa quando terminar.

## Quando o arquivo já existe

A cópia não para para perguntar. Os arquivos que já existem no destino vão para uma lista, e você decide no fim, para
todos de uma vez ou um a um: **Substituir**, **Pular**, **Manter os dois** ou **Substituir se for mais novo**.

![Janela de detalhes com dois conflitos](docs/imagens/conflitos.png)

Os erros (arquivo em uso, sem permissão) também ficam numa lista, com **Tentar de novo**. Quando o problema é falta de
permissão, há também **Repetir como administrador**.

## Renomear, criar e excluir

- `F2` renomeia o item selecionado.
- `F7` (ou `Ctrl+Shift+N`) cria uma pasta nova.
- `Delete` manda para a Lixeira. `Shift+Delete` exclui de vez, depois de perguntar. Nessa pergunta o botão já marcado
  é **Cancelar**, para um `Enter` distraído não apagar nada.
- `Ctrl+Z` desfaz a última cópia, movimentação, exclusão (para a Lixeira) ou renomeação.

## Renomear em lote

Selecione dois ou mais itens e aperte `F2`. Combine as regras e veja na prévia como cada nome vai ficar:

- localizar e substituir um texto (também com expressão regular);
- acrescentar prefixo ou sufixo;
- numerar no início ou no fim;
- mudar maiúsculas e minúsculas.

![Diálogo de renomear em lote com prévia](docs/imagens/renomear-lote.png)

Nomes repetidos ou proibidos aparecem em vermelho, e o botão Renomear só liga quando está tudo certo. Um `Ctrl+Z`
desfaz o lote inteiro.

## Busca

`Ctrl+F` abre a caixa de busca no painel ativo. Digite e aperte `Enter`: o programa procura a partir da pasta aberta,
em todas as subpastas, e os resultados aparecem enquanto chegam.

- Sem acento e sem diferenciar maiúsculas: `relatorio` acha `Relatório.docx`.
- `*` e `?` funcionam como no Windows: `*.pdf`, `foto?.jpg`.
- Filtros que podem ser combinados com o nome:

  | Filtro | Exemplo | O que acha |
  |---|---|---|
  | `tamanho:` | `tamanho:>500mb` | arquivos maiores que 500 MB |
  | `data:` | `data:semana`, `data:hoje`, `data:2026` | modificados nesse período |
  | `tipo:` | `tipo:imagem`, `tipo:pasta` | só esse tipo de item |
  | `ext:` | `ext:pdf,docx` | só essas extensões |
  | `conteudo:` | `conteudo:"contrato"` | arquivos que têm esse texto dentro |

![Busca por arquivos maiores que 500 MB](docs/imagens/busca.png)

Nos resultados dá para copiar, mover, excluir e abrir como numa pasta comum. `Ctrl+Enter` abre a pasta onde o item
está. `Esc` para a busca; outro `Esc` volta para a pasta.

## Espiada

Selecione um arquivo e aperte `Espaço` para ver o conteúdo sem abrir outro programa: fotos, textos, vídeos, PDF e
documentos. `Espaço` de novo fecha.

<p>
  <img src="docs/imagens/espiada-foto.png" alt="Espiada de uma foto" width="49%">
  <img src="docs/imagens/espiada-texto.png" alt="Espiada de um arquivo de texto" width="49%">
</p>

## Miniaturas

No menu **Visualizar**, escolha como ver a pasta: **Ícones grandes** (`Ctrl+Shift+2`), **Ícones médios**
(`Ctrl+Shift+3`) ou **Detalhes** (`Ctrl+Shift+6`). Fotos e vídeos mostram a miniatura. Cada aba guarda o seu modo.

![Pasta de fotos em ícones grandes](docs/imagens/miniaturas.png)

## Tamanho das pastas

O Explorador não mostra o tamanho das pastas. No B.Explorer, `Ctrl+Shift+S` (ou **Mais comandos > Calcular tamanho das pastas**)
calcula o tamanho de cada pasta aberta e preenche a coluna Tamanho.

![Coluna de tamanho preenchida nas pastas](docs/imagens/tamanho-pastas.png)

O **mapa de espaço** (**Mais comandos > Mapa de espaço...**) mostra o que ocupa mais lugar, com a porcentagem de cada
item. Um duplo clique numa pasta entra nela e mede o que tem dentro.

![Mapa de espaço da pasta Documentos](docs/imagens/mapa-espaco.png)

## ZIP

- **Abrir como pasta:** `Enter` num arquivo `.zip` mostra o que tem dentro, como se fosse uma pasta. Dá para navegar,
  espiar e copiar os arquivos para fora.
- **Compactar:** selecione os itens e use **Mais comandos > Compactar para arquivo ZIP**.
- **Extrair:** selecione o `.zip` e use **Mais comandos > Extrair aqui** ou **Extrair para pasta**.

![Pasta dentro de um arquivo ZIP aberta no painel esquerdo](docs/imagens/zip-como-pasta.png)

Compactar e extrair também entram na fila, com progresso, pausa, cancelamento e `Ctrl+Z`. ZIPs perigosos (que tentam
gravar fora da pasta ou que explodem de tamanho ao extrair) são recusados antes de sair qualquer arquivo.

## Comparar pastas

Abra uma pasta em cada painel e aperte `Shift+F2`. Cada item ganha uma marca:

- **igual**: mesmo nome, tamanho e data;
- **diferente**: o motivo aparece junto (mais novo, mais antigo, tamanho);
- **só aqui**: só existe deste lado;
- **pasta**: subpasta que existe dos dois lados.

![Comparação entre a pasta Documentos e a pasta Backup](docs/imagens/comparar-pastas.png)

Depois, `Ctrl+Shift+F2` seleciona o que é diferente ou falta do outro lado, e `F5` copia. É um jeito rápido de
atualizar um backup. Em **Mais comandos** dá para comparar pelo conteúdo dos arquivos, não só pela data e tamanho.

## Favoritos

`Ctrl+D` adiciona a pasta aberta aos favoritos, que ficam na barra lateral e no botão de estrela. Para tirar um,
abra o menu da estrela e clique com o botão direito no favorito.

## Celulares

Um celular ligado por cabo aparece na barra lateral, em **Aparelhos**. Dá para entrar nas pastas e copiar fotos e
vídeos para o computador com `F5` ou arrastando.

- **iPhone:** desbloqueie a tela e toque em **Confiar** quando ele perguntar.
- **Android:** escolha **Transferência de arquivos** no aviso de USB do celular.

Se o cabo sair no meio da cópia, ela espera o aparelho voltar. Mover e excluir não funcionam no celular, porque o
aparelho não dá como fazer isso com segurança.

## Mais recursos

- **Menu do Windows:** o botão direito mostra o mesmo menu do Explorador, com as opções dos seus programas.
- **Propriedades:** `Alt+Enter`. **Copiar caminho:** em **Mais comandos**.
- **Tema claro e escuro:** o botão de sol/lua no canto de cima.

  ![Janela principal no tema claro](docs/imagens/tema-claro.png)

- **Abrir pastas com o B.Explorer:** em **Mais comandos > Opções...**, marque **Abrir pastas com o B.Explorer**. A
  partir daí, abrir uma pasta pelo Windows (e o `Win+E`) abre o B.Explorer. Para voltar ao normal, desmarque a mesma
  caixa.
- **Ejetar pen drive:** o **Ejetar** do Windows funciona mesmo com uma pasta do pen drive aberta. Se houver uma cópia
  usando a unidade, o programa não deixa ejetar e diz qual é.
- **Uma janela só:** abrir o B.Explorer de novo traz para a frente a janela que já está aberta.

## Atalhos

| Tecla | O que faz |
|---|---|
| `F5` / `F6` | Copiar / mover para o outro painel |
| `Shift+F5` / `Shift+F6` | Copiar / mover com opções |
| `F2` | Renomear (em lote com vários itens) |
| `F7` | Nova pasta |
| `Delete` / `Shift+Delete` | Lixeira / excluir de vez |
| `Ctrl+Z` | Desfazer |
| `Ctrl+C` / `Ctrl+X` / `Ctrl+V` | Copiar / recortar / colar |
| `Espaço` | Espiar o arquivo |
| `Ctrl+F` | Buscar |
| `Ctrl+Shift+S` | Medir o tamanho das pastas |
| `Shift+F2` | Comparar pastas |
| `Ctrl+Shift+F2` | Selecionar os diferentes |
| `Ctrl+T` / `Ctrl+W` | Nova aba / fechar aba |
| `Ctrl+Tab` / `Ctrl+Shift+T` | Próxima aba / reabrir aba fechada |
| `Backspace` | Subir uma pasta |
| `Alt+←` / `Alt+→` | Voltar / avançar |
| `Ctrl+L` | Digitar o endereço |
| `Ctrl+R` | Atualizar |
| `Ctrl+H` | Mostrar itens ocultos |
| `Ctrl+A` | Selecionar tudo |
| `Ctrl+D` | Adicionar aos favoritos |
| `Alt+Enter` | Propriedades |
| `Ctrl+Shift+2` / `3` / `6` | Ícones grandes / médios / detalhes |

## Compilar

Feito em C# 5 para o .NET Framework 4.8, que já vem no Windows 10 e 11. Não precisa instalar nada para compilar. Na
pasta do projeto:

```
cmd /c .\build.cmd          gera bin\B.Explorer.exe
cmd /c .\build.cmd test     compila e roda os testes automáticos
cmd /c .\build.cmd setup    gera também o instalador bin\B.Explorer.Setup.exe
```

As regras finas, os limites de cada função, as medidas de desempenho e as opções de linha de comando estão em
[docs/DETALHES.md](docs/DETALHES.md).

Licença MIT.
