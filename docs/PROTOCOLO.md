# Protocolo QuestVR PC — versão 1

Contrato entre o **aplicativo de PC** (este repositório) e o
**QuestVR Android**. Qualquer cliente que fale este protocolo funciona.

## Portas

| Porta | Transporte | Uso |
|---|---|---|
| 7777 | TCP | Sessão: vídeo, pose da cabeça, ping, controle |
| 7778 | UDP | Descoberta do PC na rede local |

## Descoberta (UDP 7778)

O celular envia um datagrama broadcast com o texto exato:

```
QUESTVRPC_DISCOVER_V1
```

O PC responde (unicast) um JSON:

```json
{ "name": "PC-DO-ADÃO", "protocol": 1, "tcpPort": 7777, "host": "192.168.0.10" }
```

Se a descoberta falhar (roteador bloqueando broadcast), o celular pode
conectar direto no IP do PC, porta 7777 — o PC mostra os IPs na tela.

## Sessão (TCP 7777)

Cada mensagem é um quadro binário:

```
[1 byte: tipo][4 bytes: tamanho do payload, little-endian][payload]
```

Payload máximo: 8 MiB. JSON sempre em UTF-8, campos em camelCase.

| Tipo | Nome | Direção | Payload |
|---|---|---|---|
| 1 | Hello | celular → PC | JSON `{device, protocol, screenWidth, screenHeight, mode, deviceId?, audio?}` |
| 2 | Welcome | PC → celular | JSON `{server, protocol, width, height, fps, codec, mode}` |
| 3 | VideoFrame | PC → celular | binário, ver abaixo |
| 4 | HeadPose | celular → PC | JSON, ver abaixo |
| 5 | Ping | qualquer | 8 bytes: timestamp ms (int64 LE) |
| 6 | Pong | resposta | mesmo timestamp do Ping |
| 7 | Control | qualquer | JSON `{action, value?}` — `recenter`, `mode` |
| 8 | Bye | qualquer | vazio |
| 9 | Gamepad | celular → PC | JSON `{lx, ly, rx, ry, lt, rt, buttons}` |
| 10 | Audio | PC → celular | `[4 bytes: taxa Hz int32 LE][PCM 16 bits estéreo]` |

### Gamepad (tipo 9)

Eixos de -1 a 1 (y negativo = para cima), gatilhos de 0 a 1. Bits de
`buttons`: ✕=1, ○=2, □=4, △=8, L1=16, R1=32, Share=64, Options=128,
L3=256, R3=512, cima=1024, baixo=2048, esquerda=4096, direita=8192.
O celular reenvia o estado a cada quadro enquanto algo estiver apertado;
o PC solta tudo após 1 s sem notícias ou quando a conexão cai.

### Audio (tipo 10)

Só é enviado se o Hello trouxer `"audio": true`.

### VideoFrame (tipo 3)

```
[8 bytes: timestamp ms int64 LE][2 bytes: largura uint16 LE]
[2 bytes: altura uint16 LE][JPEG]
```

`codec` no Welcome é `"jpeg"` na v1. O PC envia no FPS configurado e
**descarta quadro atrasado** em vez de enfileirar, para não acumular
latência. O celular deve mostrar o quadro mais novo que tiver — e
também descartar na recepção/decodificação, nunca enfileirar.

### HeadPose (tipo 4)

```json
{
  "seq": 123,
  "timestampMs": 1735689600000,
  "qx": 0.0, "qy": 0.0, "qz": 0.0, "qw": 1.0,
  "yawDeg": 12.5, "pitchDeg": -3.0, "rollDeg": 0.4
}
```

- `yawDeg`: rotação horizontal da cabeça, graus, cresce virando para a direita.
- `pitchDeg`: rotação vertical, graus, cresce olhando para cima.
- `rollDeg`: inclinação lateral (o PC ignora na v1; reservado).
- Quaternion: reservado para o nível 2 (SteamVR); envie se tiver.
- Frequência sugerida: a cada quadro de renderização (30–90 Hz).
- O PC converte **diferenças** de yaw/pitch em movimento relativo do
  mouse. A primeira pose após conectar (ou após `recenter`) é a
  referência e não move o mouse.

### Modos de exibição (`mode`)

- `"flat"` — **Tela plana**: monitor gigante no VR para jogos sem
  suporte 360° (ex. Death Stranding). O PC **ignora** a pose da cabeça
  para o mouse; o celular mostra um painel confortável na frente.
- `"immersive"` — **360° Imersivo**: jogos com visão 360° (ex.
  Minecraft). A cabeça controla a câmera (mouse) e o celular mostra
  uma tela bem mais larga e envolvente.

O celular informa o modo no Hello, o PC confirma no Welcome e qualquer
lado pode trocar sem desconectar com
`{"action":"mode","value":"flat"}` (ou `"immersive"`); o outro lado
aplica e recentraliza a referência da cabeça. Clientes antigos, sem o
campo `mode`, são tratados como `"immersive"` (compatível com a v1).

### Heartbeat e reconexão

O PC manda Ping a cada 1 s; o celular responde Pong com o mesmo
timestamp (e vice-versa). Quem ficar 8 s (PC) ou 6 s (celular) sem
receber nada encerra a conexão. Se a conexão cair, o celular pode reconectar
e mandar um novo Hello — o PC aceita um cliente por vez e recentraliza
a visão a cada conexão.

## Segurança

Protocolo para **rede local confiável**. Um celular novo só entra depois
que a pessoa aceita a pergunta que aparece no PC: nesse intervalo o PC
manda `{"action":"approval"}` e, se recusado, `Bye`. O `deviceId`
aceito fica salvo e não é perguntado de novo. Não há criptografia: quem
consegue escutar a rede consegue ver o vídeo e copiar o `deviceId`.
Não exponha a porta 7777 na internet.
