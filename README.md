# JMD

O JMD é uma caixa de ferramentas residente para Windows. A paleta e os atalhos globais permitem executar ações sobre texto e automatizar tarefas sem trocar de janela. O padrão é manter configurações e histórico localmente; recursos de rede e serviços externos são opcionais e precisam ser configurados.

## O que o JMD oferece

- **Paleta e atalhos globais:** pesquisar e executar comandos; atalhos podem ser alterados e comandos desativados.
- **Ferramentas de texto:** converter listas para SQL `IN`, alterar maiúsculas/minúsculas e formatar ou compactar JSON e XML.
- **Snippets e rascunhos:** salvar textos pelo título, inserir conteúdo reutilizável e guardar/restaurar rascunhos.
- **Toolbox por aplicativo:** `Ctrl+Alt+U` mostra botões de comandos e workflows sobre a janela em foco, com posição persistente e ícones configuráveis.
- **Workflow Studio:** montar workflows em um diagrama, gravar interações do desktop e revisar etapas, condições, variáveis e parâmetros antes de salvar.
- **Tarefas:** criar e acompanhar tarefas, checklists, lembretes e referências a arquivos ou URLs.
- **Voz:** acionar comandos e transcrever fala com os mecanismos disponíveis nas configurações do Jey.
- **Android e rede local:** descobrir computadores por broadcast, aprovar identidades por chave pública, reconectar aparelhos conhecidos, executar comandos autorizados, consultar tarefas e compartilhar a tela. QR segue disponível como alternativa.
- **Histórico e energia:** consultar ações recentes e pedir ao Windows para manter a tela ativa durante uma atividade.

Os recursos disponíveis dependem da configuração e dos dispositivos conectados. A integração Android usa a rede local; não exponha a porta do JMD diretamente à internet. Para o contrato de pareamento, autenticação e compartilhamento, consulte [a documentação da API](docs/api/jmdroid-api.md).

## Documentação

- [Visão do produto](docs/visao/README.md)
- [Requisitos e limites](docs/requisitos/README.md)
- [Arquitetura](docs/arquitetura/README.md)
- [Planejamento](docs/planejamento/README.md)
- [Decisões técnicas](docs/decisoes/README.md)
- [Riscos conhecidos](docs/riscos/README.md)
- [Casos de uso](docs/use-cases/README.md)
- [Testes e validação no Windows](docs/testes/README.md)
- [API local para Android](docs/api/jmdroid-api.md)
- [Toolbox por aplicativo](docs/application-toolbox.md)
- [Ícones dos comandos](docs/assets/command-icons.svg)
- [Instalador](installer/README.md)

## Stack e estrutura

- C# com .NET 10 e interface WPF.
- APIs Win32 isoladas no projeto `JMD.Windows`.
- NSIS para o instalador Windows por usuário.
- `src/JMD.App`: aplicação residente e interface.
- `src/JMD.Core`: políticas, modelos e serviços compartilhados.
- `src/JMD.Tools`: transformações de texto.
- `src/JMD.Windows`: atalhos globais, clipboard e automação de entrada.

## Executar no Windows

Com o SDK .NET 10 instalado:

```powershell
dotnet build .\JMD.sln
dotnet run --project .\src\JMD.App\JMD.App.csproj
```

Por padrão, `Alt+J` abre a paleta, `Ctrl+Shift+I` formata o clipboard para SQL `IN`, `Ctrl+Alt+I` transforma uma seleção, `Ctrl+Shift+Y` procura snippets e `Ctrl+Alt+Shift+Y` salva uma seleção como snippet. Os atalhos são configuráveis e podem estar indisponíveis se outra aplicação já os tiver registrado.

O comando de seleção copia o texto antes de transformar. Se a transformação falhar, a seleção continua no lugar; se a colagem final falhar, o resultado fica no clipboard para colagem manual. Aplicativos elevados, sessões remotas e campos protegidos podem bloquear atalhos ou entrada sintetizada. A compatibilidade deve ser confirmada por aplicativo; veja a [matriz de validação no Windows](docs/testes/validacao-windows.md).

Para classificar workflows antigos salvos como `Open`, execute `./tools/Organize-Workflows.ps1` no PowerShell. A execução padrão só mostra uma prévia. Para aplicar a conversão ao `settings.json` do usuário, use `./tools/Organize-Workflows.ps1 -Apply`; o script cria um backup ao lado do arquivo antes de salvar. Um arquivo alternativo pode ser selecionado com `-Path`.

## Busca em arquivos

`Ctrl+Alt+L` reconhece caminhos locais, UNC e URLs `file://` na seleção ou no clipboard. Arquivos e pastas selecionados no Explorer definem o escopo; sem seleção, a pasta atual é usada quando identificada. Os caminhos ficam visíveis para revisão antes de iniciar a busca. Em janelas com várias abas, a seleção copiada da aba ativa tem prioridade; contextos ambíguos não escolhem uma aba arbitrariamente.

Abra **Extensões e total de arquivos** para contar os arquivos do escopo e escolher quais extensões pesquisar. A lista mostra a quantidade por extensão, incluindo **Sem extensão**, e o total selecionado. Use **Marcar todas**, **Desmarcar todas** e **Atualizar contagem**; não é necessário informar um texto para contar os arquivos. A contagem é cancelável e não lê o conteúdo dos arquivos. Ao mudar caminhos, filtros ou a opção de subpastas, atualize a contagem para selecionar novamente as extensões.

A leitura usa de 2 a 8 arquivos em paralelo, conforme o processador. Cada pasta é enumerada uma vez por caminho informado, mesmo com vários filtros de extensão. Arquivos com erro são listados e os demais continuam sendo pesquisados. O cancelamento e o limite de 5.000 resultados são preservados.

## Toolbox por aplicativo

Com um aplicativo em foco, pressione `Ctrl+Alt+U` para mostrar seu toolbox. Inicialmente ele contém apenas **Configurar**. Escolha os comandos e workflows, organize a ordem e opte por ícones compactos ou ícones com nomes. Arraste qualquer borda para reposicionar; a posição é salva em relação à área da janela e acompanha movimentos e redimensionamentos.

O atalho novamente esconde o toolbox daquele aplicativo. Ao mudar de aplicativo, ele desaparece ou é substituído pelo toolbox habilitado do outro software. Perfis, botões, orientação e posição são preservados entre sessões. **Criar workflow no Studio**, nas configurações do toolbox, permite criar uma automação exclusiva do aplicativo e adicioná-la como botão ao salvar.

Os comandos usam ícones vetoriais próprios. Na aba **Workflow** do Studio, use **Escolher imagem** para personalizar o ícone de um workflow ou **Restaurar padrão** para recuperar o desenho padrão. A mesma imagem é usada na paleta e nos toolboxes. Consulte [o guia do toolbox](docs/application-toolbox.md).

## Workflow Studio

Na paleta (`Alt+J`), procure **Workflow Studio · Gravar interações** para abrir a toolbox em overlay. O comando **Criar atalho personalizado** e a edição de workflows existentes abrem o Studio completo.

1. Inicie **Gravar interações** e use os aplicativos normalmente. A captura é iniciada explicitamente e termina ao fechar o overlay.
2. Use **Pausar / Continuar** para excluir interações da sequência. A toolbox permite adicionar abertura de arquivo, texto, atalhos, seleção de campo e pausas.
3. Clique em **Salvar · Revisar** para levar a gravação ao diagrama. Isso adiciona etapas ao rascunho; a gravação só vira um workflow persistido ao clicar em **Salvar workflow** no Studio.
4. Selecione um nó para editar suas propriedades, arraste para reordenar e use os conectores **Sim / Não** para escolher os destinos de condições. Desfazer/refazer preserva os identificadores e as conexões. Uma etapa que recebe conexões precisa ser redirecionada antes de ser removida.
5. Na aba **Workflow**, escolha nome, atalho opcional e frases do Jey. Use **Testar workflow** para executar o rascunho no computador antes de salvar.

O gravador prefere nomes/IDs acessíveis únicos. Quando um campo expõe seu valor, as edições são agrupadas em uma etapa de preenchimento, incluindo a limpeza do campo. Cliques sem um controle identificável usam posições relativas à janela; revise-os se o layout do aplicativo mudar. Trocas de janela são gravadas pelo título; substitua títulos variáveis por `process:nome` quando apropriado. Os atalhos do próprio JMD ficam suspensos durante a gravação e são restaurados ao voltar ao Studio.

Em **Aplicativos**, use **Maximizar janela** ou **Mover e redimensionar janela** para preparar o aplicativo antes das interações. Informe o título ou `process:nome`; deixe vazio para usar a janela da etapa anterior. Para mover e redimensionar, preencha `X,Y,largura,altura` em pixels absolutos da tela, por exemplo `100,100,1280,720`. X e Y aceitam valores negativos para monitores à esquerda ou acima do principal. O redimensionamento restaura uma janela maximizada antes de aplicar as medidas. A reprodução de cliques preserva o estado maximizado e usa a mesma referência de pixels físicos da gravação, inclusive em monitores com escalas diferentes.

Campos identificados pelo Windows como senha não entram na gravação. Textos capturados são literais por padrão; desmarque essa opção na etapa para usar `{{variaveis}}`. A gravação de navegadores usa a acessibilidade do Windows e os cliques/atalhos; não exige alterar a extensão de áudio. Aplicativos elevados, campos sem acessibilidade, IME e layouts de teclado precisam de conferência na sessão Windows de destino.

A biblioteca tem as opções **Ações**, **Exemplos comuns** e **Componentes**. Os exemplos incluem nome/e-mail, navegação de linhas no Excel, terminal do VS Code e listas. Selecione etapas com Ctrl ou Shift para copiar/colar, agrupar, desativar ou criar um componente. **Criar componente** salva o trecho na biblioteca e o substitui por uma chamada com mapeamentos de entrada e saída; **Salvar como componente reutilizável**, na aba Workflow, salva o fluxo inteiro como componente.

As propriedades atualizam o rascunho automaticamente. Use **Testar etapa · F10**, **Executar daqui**, pontos de parada e os controles **Pausar / Continuar / Próxima etapa / Parar** do overlay para conferir a execução. O painel de resultados leva à etapa correspondente; a aba Variáveis e o overlay mostram os valores atuais, ocultando os segredos cadastrados. Entradas ainda não fornecidas são solicitadas ao executar. **Regravar seleção** substitui o trecho capturado quando as conexões permitem.

Na gravação, **Registrar posição, tamanho e monitor ao trocar de janela** fica ativado por padrão. A etapa **Preparar janela gravada** restaura a configuração, aguarda a janela responder e a geometria estabilizar. Quando a primeira interação usa um controle acessível, ele também é usado como condição de prontidão. **Capturar janela atual** registra manualmente a última janela externa usada. Se o monitor gravado estiver ausente, a etapa pode usar o principal e ajustar a janela à área útil; desative essa opção para exigir o monitor original. Um controle de prontidão pode ser editado no Studio para aguardar conteúdo carregado pela rede.

Atalhos gravados preservam o código físico de teclas OEM, incluindo a tecla de aspas de teclados ABNT2. Gravações antigas no formato `Ctrl+VK C0` também são aceitas. A etapa Atalho permite **Capturar combinação de teclas** para evitar ambiguidades de layout.

Para aplicativos sem controles acessíveis, há **Clicar por imagem**, **Aguardar imagem** e **Ler texto da tela (OCR)**. Use uma referência visual única na mesma escala, mantenha o alvo visível e mova o overlay se ele cobrir a região. O OCR usa o mecanismo local do Windows e os idiomas instalados no perfil. Consulte [o guia do Studio](docs/workflow-studio.md) para exemplos e limites.

O formato das etapas existentes é preservado. Workflows antigos continuam usando o mesmo executor, inclusive condições, variáveis, perfis do Chrome, monitor de destino e chamadas a outros workflows.

## Instalar

O instalador publicado inclui o runtime do .NET. Com o repositório público, abra o PowerShell e execute:

```powershell
irm https://raw.githubusercontent.com/deggau/jmd/main/installer/install.ps1 | iex
```

O script baixa o instalador x64 da release mais recente, verifica o SHA-256 e abre o assistente. Para compilar um instalador localmente, consulte [installer/README.md](installer/README.md).

## Limites conhecidos

- Atalhos globais dependem de disponibilidade no Windows e podem conflitar com outros programas.
- A substituição de texto depende de o aplicativo aceitar `Ctrl+C`/`Ctrl+V` sintetizados e manter a janela de origem ativa.
- O compartilhamento Android depende de pareamento, conectividade na rede local e consentimento de captura no aparelho.
- Validação de interação com Win32, clipboard real e aplicativos de terceiros precisa ser feita em uma sessão Windows; os testes automatizados cobrem principalmente regras e lógica isoladas.
