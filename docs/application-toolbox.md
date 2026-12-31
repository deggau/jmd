# Toolbox por aplicativo

## Uso

1. Ative uma janela do aplicativo desejado e pressione **Ctrl+Alt+U**.
2. O primeiro toolbox contém apenas o botão **Configurar**. Clique nele para escolher comandos JMD e workflows.
3. Pesquise na lista da esquerda, selecione um comando e clique em **Adicionar ao toolbox →** (ou dê dois cliques no comando). O botão aparece na lista da direita, com a contagem atualizada. Altere a ordem com **Subir/Descer**, remova botões ou escolha um nome curto.
4. Escolha a orientação vertical ou horizontal, os nomes junto aos ícones, tamanho dos botões e limites de largura/altura. Escolha a cor e confira a prévia. Clique em **Salvar toolbox**.
5. Arraste as bordas para ajustar a posição. Para redimensionar o toolbox e os botões proporcionalmente, arraste a alça no canto inferior direito. O cursor indica a ação de cada área.
6. Pressione **Ctrl+Alt+U** novamente para esconder o toolbox daquele aplicativo.

Um perfil é criado apenas após a primeira ativação do atalho naquele aplicativo. Perfis habilitados reaparecem ao voltar ao software; um perfil escondido pelo atalho permanece escondido até ser ativado novamente. A escolha é preservada entre sessões.

Ao sair do aplicativo, o toolbox desaparece. Se outro aplicativo em foco tiver um perfil habilitado, seu toolbox será mostrado. Minimizar ou fechar a janela também oculta o overlay. As configurações do toolbox e o Studio ocultam o overlay durante a edição.

## Posição e identidade

O perfil usa o caminho do executável, sem depender do título do documento ou da janela. Duas janelas do mesmo executável compartilham os botões e a posição relativa. Instalações em caminhos diferentes têm perfis diferentes. Se o Windows não disponibilizar o caminho, a identificação usa o nome do processo.

A posição é armazenada como proporção da área disponível da janela. Um toolbox junto à borda direita permanece junto à borda direita ao redimensionar. A posição é limitada à área útil visível do monitor. **Redefinir posição** volta à borda direita, perto do primeiro quarto da altura da janela.

Os botões usam uma janela que não pede ativação. Acioná-los mantém a seleção e o campo de texto do aplicativo de destino. Antes de executar, o JMD confere se a janela ainda é a mesma; um clique em um overlay desatualizado não redireciona silenciosamente o comando para outro programa.

O toolbox aceita até 40 comandos, além do botão de configuração. Comandos desativados no JMD e workflows removidos não são executados; os botões podem ser removidos ou substituídos na configuração.

## Tamanho e cor

As configurações oferecem escala de **60% a 200%**, aplicada a ícones, nomes e espaçamento dos botões. A alça no canto inferior direito do overlay ajusta essa mesma escala sem abrir a configuração. O tamanho é salvo para cada aplicativo, junto com a posição relativa.

**Largura máxima** e **Altura máxima** controlam o espaço disponível para reorganizar os botões em linhas ou colunas. Os valores usam unidades de layout do Windows, com ajuste automático ao DPI do monitor e à área da janela.

Escolha uma cor pronta, abra **Outra cor…** ou digite um código **#RRGGBB**. Os nomes dos botões alternam automaticamente entre preto e branco para manter o contraste. A prévia acompanha os ajustes; **Cancelar** descarta as alterações feitas na configuração. Perfis existentes mantêm o tamanho e o fundo escuro anteriores até serem editados.

## Criar workflows específicos

Nas configurações, clique em **Criar workflow no Studio**. A opção **Novo workflow exclusivo deste aplicativo** fica marcada por padrão.

O Studio recebe a janela do aplicativo como destino inicial. Ao salvar, o workflow é adicionado automaticamente ao toolbox. Se a criação for cancelada, nenhum botão é criado. Os outros ajustes do toolbox confirmados ao abrir o Studio já terão sido salvos.

Workflows exclusivos aparecem apenas na paleta e nas listas do aplicativo correspondente. O executor confere o aplicativo antes de iniciá-los, inclusive em chamadas por voz, atalhos e chamadas de outros workflows. As etapas do fluxo podem abrir ou alternar aplicativos deliberadamente após essa verificação inicial.

Na aba **Workflow** do Studio, desmarque **Usar somente em …** para tornar uma automação global. Um workflow global pode ser adicionado a vários toolboxes. Os componentes reutilizáveis do Studio também continuam disponíveis.

## Ícones

Os comandos internos têm desenhos vetoriais próprios, usados tanto na paleta quanto no toolbox. A [prévia dos ícones](assets/command-icons.svg) apresenta os desenhos do catálogo.

Todo workflow novo recebe um ícone padrão de fluxo. Para alterá-lo:

1. Edite o workflow e abra a aba **Workflow**.
2. Em **Ícone do workflow**, clique em **Escolher imagem**.
3. Escolha PNG, JPEG, BMP ou ICO de até 5 MB.
4. Salve o workflow. A imagem passa a valer na paleta e em todos os toolboxes que o usam.

A imagem é convertida em uma miniatura PNG e guardada nas configurações; o arquivo original pode ser movido depois. **Restaurar padrão** recupera o ícone vetorial. Ícones existentes de workflows antigos são preservados ao editar, até o usuário escolher outra imagem ou restaurar o padrão.

## Conferência no Windows

Os testes unitários verificam identificação do aplicativo, visibilidade, geometria relativa, persistência, normalização dos perfis e cobertura do catálogo de ícones. A interação real com foco e entrada requer uma sessão Windows:

- No Bloco de Notas e no VS Code, criar toolboxes diferentes e alternar entre os aplicativos.
- Esconder um deles com Ctrl+Alt+U e conferir que ele permanece escondido ao voltar, enquanto o outro continua habilitado.
- Arrastar pelas quatro bordas, mover, redimensionar e maximizar a janela; conferir a posição relativa e repetir após reiniciar o JMD.
- Com texto selecionado, clicar em UpperCase ou Formatar seleção e conferir que a seleção do aplicativo foi preservada.
- Criar um workflow exclusivo, executá-lo no aplicativo correto e conferir que ele não é iniciado em outro aplicativo.
- Conferir o contraste das listas com seleção ativa e inativa, pesquisar e adicionar comandos pelo botão e por duplo clique.
- Ajustar escala, largura, altura e cores claras/escuras; salvar, cancelar e reiniciar. Redimensionar pelo canto e repetir em monitores com DPI diferente.
- Escolher um ícone personalizado e conferir a mesma imagem na paleta e no toolbox; restaurar o padrão.
- Minimizar e fechar janelas, trocar de monitor e abrir a configuração; conferir que nenhum overlay fica visível sobre um aplicativo diferente.

Aplicativos elevados podem exigir que o JMD tenha permissões equivalentes para executar comandos de entrada. Instalações de aplicativos que mudam de caminho podem precisar de um novo perfil. A disponibilidade de Ctrl+Alt+U depende de o atalho não estar ocupado por outro programa.
