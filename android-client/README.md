# Kit Android — cliente do Quest VR PC

Este kit é para integrar o **QuestVR Android** ao aplicativo de PC deste
repositório, sem precisar alterar nada aqui. Quem mantém o QuestVR copia
`QuestVrPcClient.kt` para o projeto Android e liga três pontos:

1. **Conectar**: botão "Jogar no PC" no dock/menu chama
   `client.connect()` (descoberta automática na rede local) ou
   `client.connect(host = "192.168.0.10")` para IP manual.
2. **Imagem**: o callback `onFrame(bitmap)` recebe cada quadro do PC.
   Desenhe o bitmap como textura nos dois olhos (tela dividida), no
   lugar do painel do navegador, reaproveitando a distorção de lentes
   que o QuestVR já tem.
3. **Cabeça**: a cada quadro, envie a pose do `HeadTracker` com
   `client.sendHeadPose(qx, qy, qz, qw, yaw, pitch, roll)`.
   O PC converte em movimento do mouse no jogo.
   Toque longo / botão centralizar também pode chamar
   `client.sendRecenter()`.
4. **Modos**: `client.sendMode("flat")` para Tela plana (monitor
   gigante, jogos sem 360° como Death Stranding; não envie pose ou o
   PC ignora) e `client.sendMode("immersive")` para 360° (Minecraft).
   O callback `onMode` avisa quando o PC troca o modo.

Permissões Android necessárias: `INTERNET` (e, para broadcast UDP em
algumas redes, `CHANGE_WIFI_MULTICAST_STATE` se a descoberta falhar —
nesse caso a conexão manual por IP continua funcionando).

Protocolo completo em [`../docs/PROTOCOLO.md`](../docs/PROTOCOLO.md).

> Estado honesto: este kit é a referência do protocolo; a integração
> real já vive no QuestVR (`PcClient.kt`, com decodificação em thread
> separada e descarte de quadros atrasados).
