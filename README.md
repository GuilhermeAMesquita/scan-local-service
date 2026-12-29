# Scanner local — Regulariza Farma

O serviço fica em `http://127.0.0.1:4545` e mantém os endpoints usados pelo app (`/health`, `/devices`, `/scan/pdf` e `/scan/png`). A interface de apoio é aberta com dois cliques no ícone da bandeja do Windows, pelo menu **Abrir painel**, ou diretamente em `http://127.0.0.1:4545/ui/status`.

O painel tem três páginas:

- **Status:** versão, ambiente, WIA, contadores da sessão, último scan, resolução efetiva e opção de iniciar com o Windows.
- **Dispositivos:** scanners vistos pelo WIA e propriedades que o driver expõe, sem alterar suas configurações ao consultar; botão de digitalização de teste em PDF.
- **Logs:** eventos recentes, busca, atualização automática e download do arquivo completo.

O log fica em `%LOCALAPPDATA%\RegularizaFarma\Scanner\scanner-log.txt`. Ao iniciar a nova versão, o serviço tenta copiar o log antigo que ficava ao lado do executável. A interface e a API de diagnóstico aceitam apenas acesso local; o serviço continua vinculado a `127.0.0.1`.

Em **Status**, clique em **Ativar inicialização automática** depois de colocar o `.exe` em uma pasta definitiva. A opção grava somente a entrada deste conector em `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`: inicia no próximo login deste usuário, sem precisar de administrador. Ao mover ou atualizar o `.exe`, o painel avisa se a entrada aponta para um caminho antigo e oferece **Atualizar caminho**. **Desativar inicialização automática** remove a entrada. O conector continua rodando na bandeja do Windows até ser encerrado normalmente.

## Teste em Windows

1. Saia da versão antiga pelo ícone da bandeja e descompacte o pacote novo, preservando a pasta `LatoFont` junto do `.exe`.
2. Execute `ScanLocalService.exe` e abra `http://127.0.0.1:4545/ui/status`.
3. Confirme a versão **1.0.14.0** e se o scanner aparece em **Dispositivos**. Em **Status**, teste ativar e desativar a inicialização automática.
4. Faça uma captura de teste pelo botão em **Dispositivos** ou pelo Regulariza Popular; confira a resolução e as dimensões em **Status**. Para um A4 a 300 DPI, a imagem deve ter aproximadamente 2480 × 3508 pixels. O tamanho exato varia pelo driver e pela área selecionada.
5. Se a resolução ficar abaixo de 200 DPI ou houver falha, abra **Logs**, baixe o arquivo e verifique as mensagens de WIA e as dimensões capturadas.

O build automatizado em Windows compila o conector, inicia o `.exe`, confirma `/health` e as três páginas do painel, e publica um pacote `win-x64`. O teste com um scanner físico deve ser feito antes da distribuição geral.

## Recorte e alinhamento automático — pacote de teste 1.0.11

- O conector mantém o WIA, os dispositivos e as chamadas atuais do aplicativo.
- Depois da captura, o OpenCV trata a imagem localmente antes de gerar PDF/PNG.
- Detecta bordas claras sobre fundo escuro e remove margens brancas vazias.
- Corrige pequenas inclinações quando há evidência suficiente. Não gira automaticamente em 90 graus.
- Preserva documentos separados que sejam detectados na mesma captura.
- Usa PNG sem perdas, sem binarizar/apagar assinaturas, sem ampliar para fingir maior resolução e sem enviar a imagem a outro serviço.
- Acrescenta margem de segurança ao redor da área detectada. Marcas muito claras, fundo irregular ou bordas pouco visíveis ainda precisam ser conferidos pelo operador.
- Em imagens em branco, falhas da biblioteca ou análise inconclusiva, devolve a captura original. Não descarta páginas em branco automaticamente.

Abra o painel local (dois cliques no ícone da bandeja) e use **Recortar e alinhar automaticamente** para ativar/desativar. A preferência é salva somente neste usuário do Windows e vale para as próximas capturas. Para integração/testes, `/scan/pdf?autoProcess=false` e `/scan/png?autoProcess=false` desativam o tratamento naquela requisição.

### Como testar este pacote

1. Encerre o conector antigo pelo ícone da bandeja. Não execute as versões ao mesmo tempo.
2. Extraia **toda** a pasta do ZIP, incluindo `LatoFont` e `LICENSES`, em uma pasta definitiva.
3. Execute `ScanLocalService.exe` e confira a versão **1.0.14.0** e a opção de recorte no painel.
4. Teste uma receita inteira, um cupom pequeno e um documento com assinatura perto da borda.
5. Compare com o ajuste desativado. Confira todas as páginas, carimbos, assinaturas e códigos antes de usar no atendimento.
6. Para iniciar com o Windows, ative/atualize a opção no painel depois de definir a pasta definitiva.

Este executável é portátil e inclui o .NET necessário. A versão 1.0.11 com recorte deve ser identificada também pela opção no painel, pois já havia um pacote 1.0.11 anterior sem este recurso. Ainda precisa de validação em scanners físicos de modelos diferentes antes da distribuição geral.

## Correção 1.0.14
O PDF acompanha a proporção da imagem processada, sem recolocá-la em A4. O painel informa se houve ajuste, se a detecção preservou o original ou se ocorreu falha de processamento. Sem uma captura do scanner afetado, a causa da ausência de recorte nesse equipamento ainda não foi confirmada.

## Correção 1.0.14
Retângulos que ocupam quase toda a captura passam por uma segunda análise de conteúdo. Molduras longas restritas à periferia são desconsideradas no cálculo do recorte; marcas isoladas e elementos internos permanecem. O log informa se a área final realmente diminuiu. Validar no scanner físico: testes sintéticos não reproduzem integralmente o driver HP.

## Correção 1.0.14
Adiciona contornos internos por arestas para documentos claros sobre mesas claras com sombras/textura. Usa contornos fechados com suporte de borda, preserva documentos separados e rejeita o recorte se detectar grupos de texto/assinatura fora dos candidatos. Documentos reais de clientes não fazem parte do código nem do pacote de testes público.
