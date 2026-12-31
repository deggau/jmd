# Workflow Studio

## Criar e conferir um fluxo

1. Abra o Studio pela paleta e escolha **Gravar interações**, ou adicione ações pela biblioteca.
2. Deixe a preparação automática das janelas ativada para registrar monitor, posição, tamanho e estado maximizado ao mudar de aplicativo. Use **Capturar janela atual** para registrar um ajuste feito sem trocar de aplicativo.
3. Ao terminar, clique em **Salvar · Revisar**. Os passos entram no rascunho e só são persistidos quando você salva o workflow.
4. As propriedades são aplicadas automaticamente ao rascunho. Dê nomes às etapas, agrupe blocos e use **Conferir alvo na tela** para destacar o controle ou ponto que receberá a interação.
5. Use **Testar etapa · F10** para uma ação, **Executar daqui** para o restante ou **Testar workflow · F5** para tudo. Entradas não cadastradas globalmente são solicitadas apenas para o teste.

O overlay de execução permite pausar entre etapas, avançar uma etapa, continuar ou parar. Fechar esse overlay também pede a parada. Os tempos de espera, repetições, preparação de janelas e captura de voz observam a solicitação de parada. Uma chamada síncrona já entregue ao aplicativo precisa retornar para a interrupção ser processada.

Os resultados mostram o tempo e o erro de cada etapa. Selecione um resultado para abrir as propriedades da etapa. Marque **Pausar antes desta etapa** para criar um ponto de parada. Os valores das variáveis aparecem na aba Variáveis e no overlay; segredos cadastrados são mascarados.

## Exemplos e componentes

Na biblioteca, escolha **Exemplos comuns** para inserir uma sequência pronta. Cada inserção recebe identificadores próprios.

### Digitar nome e e-mail

O exemplo contém:

1. Digitar `{{nome}}`.
2. Pressionar Tab.
3. Digitar `{{email}}`.

Selecione as três etapas usando Shift ou Ctrl e clique em **Criar componente**. Salve como “Digitar nome e e-mail”. O trecho será substituído por uma chamada ao componente, com entradas iniciais:

```text
email={{email}}
nome={{nome}}
```

Outro fluxo pode chamar o mesmo componente com valores literais ou variáveis diferentes:

```text
email={{emailCliente}}
nome={{nomeCliente}}
```

A chamada usa o componente salvo, sem duplicar sua implementação. Ele também aparece na lista de workflows e pode ser editado pelo Studio. As alterações salvas valem para todos os chamadores. Variáveis produzidas no trecho extraído recebem mapeamentos de saída. Conexões para fora do trecho devem ser resolvidas antes da extração.

Para salvar o fluxo inteiro como componente, marque **Salvar como componente reutilizável** na aba Workflow. Um componente extraído é salvo imediatamente na biblioteca, mesmo que o rascunho do fluxo chamador seja descartado depois.

### Excel: próxima linha e primeira coluna

O exemplo pressiona Home e depois seta para baixo. Em uma planilha com a navegação padrão, Home volta à coluna A e Down avança uma linha. A célula deve estar selecionada, fora do modo de edição. Com Scroll Lock, opções de navegação diferentes ou foco na barra de fórmulas, confira as ações no Excel de destino.

### VS Code: terminal

Use **Capturar combinação de teclas** e pressione o atalho configurado no VS Code. A tecla de aspas do ABNT2 normalmente é registrada como `Oem3`; outros layouts podem usar outro código. A gravação preserva a tecla física, não depende de converter o caractere exibido. Códigos antigos, como `Ctrl+VK C0`, continuam sendo aceitos. A configuração de atalhos do VS Code determina a ação executada.

## Repetição e edição de blocos

Use **Repetir N vezes** ou **Para cada linha**, adicione as ações do corpo e encerre com **Fim da repetição**. As repetições aceitam até 10.000 iterações por bloco e podem ser aninhadas. Zero repetições ou uma lista vazia pulam o corpo. A variável de cada item é restaurada ao sair do bloco. Conexões não podem atravessar seus limites. Para executar a partir de uma repetição, selecione seu início.

Use Ctrl+C, Ctrl+V, Ctrl+D, Ctrl+A, Ctrl+Z e Ctrl+Y para copiar, colar, duplicar, selecionar tudo, desfazer e refazer. Quando um campo de texto está em edição, seus atalhos continuam pertencendo ao campo. Delete remove as etapas selecionadas quando o foco está fora dos campos. Blocos copiados preservam as conexões internas com novos identificadores. As conexões externas são validadas antes da execução.

**Regravar seleção** substitui as etapas após uma gravação aceita. Se houver conexões chegando de fora, a nova gravação é inserida após a seleção para manter os destinos existentes. A configuração **Novas tentativas** repete a ação em caso de falha; use-a considerando que uma ação pode ter sido parcialmente aplicada antes de falhar.

## Preparação e carregamento das janelas

**Preparar janela gravada** guarda o alvo, as medidas em pixels físicos, a área útil e o identificador do monitor, além do estado normal ou maximizado. Ao executar:

1. Aguarda a janela existir e responder ao Windows.
2. Restaura a configuração no monitor gravado.
3. Ajusta as medidas à área útil e aguarda a geometria estabilizar.
4. Aguarda o controle de prontidão, se configurado, ficar visível e habilitado.

A posição é preservada em relação à área útil do monitor. Se o monitor mudar de posição no desktop, a janela acompanha essa mudança. Se ele estiver ausente, a opção de fallback usa o monitor principal; desativá-la faz a etapa interromper com um erro claro. Resoluções menores reduzem a janela para mantê-la visível. O aplicativo pode impor tamanhos mínimos ou um layout diferente.

Uma janela responder ao Windows não significa que todos os dados de rede terminaram de carregar. O Studio infere o controle de prontidão quando a primeira interação gravada o identifica. Você também pode informar manualmente `id:AutomationId` ou `name:nome acessível`. A inferência não espera por um controle que só aparece depois de outro clique ou de trocar de janela.

## Imagem e OCR

**Clicar por imagem** e **Aguardar imagem** permitem escolher uma referência ou capturar uma região da tela. A busca ocorre na janela ativa, em pixels da mesma escala, e exige uma ocorrência única com aparência praticamente idêntica. Mudanças de tema, zoom, DPI, conteúdo ou oclusão podem impedir a correspondência. Uma referência ambígua não produz clique.

**Ler texto da tela (OCR)** captura a região selecionada e guarda o texto em uma variável. A região usa coordenadas absolutas: prepare a janela antes da leitura. A operação usa o OCR local do Windows por meio do Windows PowerShell, sem serviço de nuvem. Ela depende de um idioma de OCR instalado no perfil, respeita o limite de imagem do mecanismo e tem um limite de 30 segundos. A captura temporária é removida após a operação. As referências visuais ficam em `%LOCALAPPDATA%\JMD\workflow-images` e devem acompanhar os workflows ao migrar de computador.

Mantenha a janela alvo visível e mova o overlay para não cobrir a região. Prefira controles acessíveis quando disponíveis.

## Conferência na sessão Windows

A suíte unitária e a compilação em outros sistemas não exercitam Win32 ou os aplicativos reais. Para validar a interação, confira na máquina Windows:

- Gravar e reproduzir `Ctrl+'` no VS Code usando o layout de teclado instalado; soltar Ctrl antes da tecla principal não deve adicionar texto à gravação.
- Gravar cliques com uma janela maximizada e repetir com escalas diferentes entre os monitores.
- Gravar a preparação em um monitor secundário, mover sua posição nas configurações do Windows e repetir; depois desconectá-lo e conferir o comportamento das duas opções de fallback.
- Aguardar um controle habilitado em um aplicativo com carregamento lento, pausar, avançar e parar durante uma espera.
- Extrair nome/e-mail como componente, salvar dois chamadores, editar o componente e confirmar que ambos usam a versão atual.
- Capturar uma imagem única, conferir que uma referência duplicada não clica e ler um texto conhecido com o OCR local.

Essas verificações precisam ser feitas no Windows; não são substituídas pelo resultado dos testes unitários.
