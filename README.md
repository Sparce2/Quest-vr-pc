# 🥽 Quest VR PC

Aplicativo de PC que conecta o seu **QuestVR Android** (celular com
giroscópio no ZEISS VR One Plus) ao computador, para jogar jogos de PC
em realidade virtual: o PC transmite a imagem do jogo para o celular e
o movimento da sua cabeça vira o olhar dentro do jogo.

Feito para o Adão, em pt-BR, sem custo e sem depender de programas pagos.

## O que já funciona (v1 — nível 1)

- ✅ Servidor Windows com interface gráfica em pt-BR (sem linha de comando)
- ✅ Transmite a tela do PC (monitor inteiro ou só a janela do jogo)
  para o celular pela rede local ou USB tethering, com baixa latência
- ✅ Recebe o giroscópio do celular e move o mouse no jogo:
  olhar ao redor com a cabeça em jogos de primeira pessoa
- ✅ Descoberta automática do PC na rede + conexão manual por IP
- ✅ Qualidade, resolução, FPS e sensibilidade ajustáveis na tela
- ✅ Centralizar a visão, estatísticas ao vivo (FPS, ping, Mb/s, descartados)
- ✅ **Dois modos**: 🖥 Tela plana (monitor gigante, Death Stranding e
  jogos sem 360°) e 🥽 360° Imersivo (cabeça gira a câmera, Minecraft)
- ✅ Perfis rápidos de qualidade: Qualidade / Equilibrado / Desempenho
- ✅ Interface no mesmo visual do QuestVR Android (cartões, azul/roxo)
- ✅ Protocolo documentado e kit de cliente Android pronto para integrar
- ✅ Testes automatizados do protocolo e da conversão cabeça → mouse

## Modos de exibição

| Modo | Quando usar | Como fica |
|---|---|---|
| 🖥 **Tela plana** | Jogos sem suporte 360°, ex. Death Stranding | Monitor gigante e confortável na frente; a cabeça **não** gira a câmera do jogo |
| 🥽 **360° Imersivo** | Jogos com visão 360°, ex. Minecraft | Tela bem mais larga e envolvente; a cabeça **gira a câmera** do jogo |

Dá para trocar de modo no programa do PC ou na aba PC do QuestVR,
sem desconectar — os dois lados ficam sincronizados pelo protocolo.

## Qualidade e atraso

- Padrão novo: **1600×900, 45 FPS, qualidade 82** (antes 1280×720/30/72).
- Perfis: **Qualidade** 1920×1080/30 FPS/90, **Equilibrado**
  1600×900/45/82, **Desempenho** 1280×720/60/72.
- Quadro atrasado é **descartado** em todas as filas (captura, envio,
  recepção e decodificação): a imagem pode pular um quadro, mas nunca
  acumula atraso. As estatísticas mostram FPS, ping, Mb/s e quantos
  quadros foram descartados.
- Menos atraso ainda: **cabo USB (tethering)** ou Wi-Fi **5 GHz** perto
  do roteador, PC no cabo de rede, perfil Desempenho se a rede for fraca.

## Como baixar o aplicativo (.exe)

O `.exe` é gerado pelo GitHub Actions, igual ao APK dos outros projetos:

Abra a aba **Actions** do repositório, entre na compilação mais
recente com sinal verde e baixe o artifact **QuestVrPc-windows**.
Dentro do zip está o `QuestVrPc.exe` (não precisa instalar nada,
nem .NET).

## Como usar

1. Abra o `QuestVrPc.exe` no PC e clique em **▶ Ligar servidor**.
2. Deixe PC e celular na mesma rede: PC no cabo de rede e celular no
   Wi-Fi **5 GHz**, ou celular ligado ao PC por **USB tethering**
   (o mais estável e com menos atraso).
3. Abra o QuestVR no celular, aba **PC**, escolha o modo
   (Tela plana ou 360°) e conecte (descoberta automática ou pelo IP).
4. Abra o jogo no PC, encaixe o celular no VR One Plus e jogue sentado.
5. Se a frente ficar torta, use **🎯 Centralizar visão** olhando para frente.

### Com Minecraft (modo 360°)

- Escolha o modo **360° Imersivo** nos dois lados.
- Use o Minecraft no PC em primeira pessoa, de preferência em janela
  (ative "Capturar só a janela do jogo" se quiser).
- Andar e quebrar blocos: controle de PS4 ou teclado/mouse como sempre.
- Olhar ao redor: com a cabeça, pelo giroscópio.
- Ajuste a **sensibilidade da cabeça** no programa até ficar natural
  (comece em 12 e mexa de 0,5 em 0,5).
- Dica: diminua a sensibilidade do mouse dentro do Minecraft se a
  câmera girar rápido demais.

Funciona do mesmo jeito com outros jogos de primeira pessoa e
simuladores sentados (corrida, voo), desde que o jogo aceite mouse
para olhar ao redor.

### Com Death Stranding e jogos sem 360° (modo Tela plana)

- Escolha o modo **Tela plana**: vira um monitor gigante no VR e a
  cabeça não gira a câmera do jogo, como numa TV enorme.
- Ande e jogue pelo controle de PS4 ou teclado/mouse, normalmente.

## Requisitos

- PC com Windows 10 ou 11 (o .exe é autossuficiente)
- Celular Android com giroscópio + VR One Plus (ou similar)
- Rede local boa: Wi-Fi 5 GHz ou USB tethering
- Controle de PS4 (recomendado) ou teclado/mouse

## Limites honestos

- **Só rotação da cabeça (3DoF)**: virar e olhar para cima/baixo
  funciona; abaixar o corpo ou andar pelo quarto, não.
- **Sem controles de movimento nas mãos**: jogos que exigem segurar e
  mover as mãos não funcionam bem. O ideal é jogo sentado, com
  controle normal.
- **A imagem é a tela do jogo dividida para os dois olhos**, não uma
  imagem 3D estereoscópica de verdade (uma câmera para cada olho).
  A sensação de estar dentro do jogo vem do olhar com a cabeça.
- **Latência**: depende da rede. Com USB ou Wi-Fi 5 GHz perto do
  roteador fica jogável; Wi-Fi 2,4 GHz longe vai travar e pode dar
  enjoo. Pare se der tontura e jogue sentado.
- **Vídeo em JPEG** (quadro a quadro): escolhido porque funciona em
  qualquer PC sem instalar codecs. Consome mais rede que H.264.

## Próximos passos (nível 2)

1. Vídeo H.264 com codificação na placa de vídeo (NVENC/AMF) e
   captura DXGI, para menos latência e mais qualidade.
3. Driver SteamVR/OpenVR (estilo ALVR): o celular vira um óculos VR
   de verdade no SteamVR, com uma imagem para cada olho — é o caminho
   para Minecraft Java + Vivecraft em VR completo.
4. Perfis de botões do controle por jogo.

## Para quem vai revisar / desenvolver

Estrutura:

```
src/QuestVrPc.Core/   Protocolo, cabeça->mouse, descoberta, estatísticas
src/QuestVrPc.App/    Aplicativo Windows (WinForms, captura, servidor)
tests/                Testes automatizados (console, sem dependências)
docs/PROTOCOLO.md     Protocolo v1 completo
```

Compilar e testar (Windows, ou Linux com o SDK do .NET 8):

```bash
dotnet run --project tests/QuestVrPc.Tests -c Release   # testes
dotnet build src/QuestVrPc.App -c Release                # aplicativo
dotnet publish src/QuestVrPc.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Decisões técnicas: C#/.NET 8 por compilar num único `.exe`
autossuficiente e ter WinForms leve; captura GDI + JPEG por funcionar
em qualquer PC sem codecs externos (upgrade documentado acima);
protocolo binário simples com JSON nos metadados, fácil de implementar
no Android e de revisar. Sem segredos no repositório; o protocolo é
para rede local confiável (ver `docs/PROTOCOLO.md`).

## Novidades 0.9

- **Permissão no PC**: um celular novo só entra depois do seu "Sim".
- **Som do PC no celular** (vale na próxima conexão).
- **Controle no celular joga no PC** (teclado e mouse, estilo Minecraft/FPS):

| Controle | PC | Controle | PC |
|---|---|---|---|
| Analógico esquerdo | W A S D | Analógico direito | mouse |
| R2 | clique esquerdo | L2 | clique direito |
| ✕ | Espaço | ○ | Shift |
| □ | R | △ | E |
| L1 / R1 | rolar o mouse | L3 / R3 | Ctrl / F |
| Options | Esc | Share | Tab |
| Setas ↑ ← → ↓ | 1 2 3 4 | Share + Options | volta ao menu do QuestVR |

- Configurações salvas em `%AppData%\QuestVrPc\config.json`.
- O cliente Android fica no repositório QuestVR (`PcClient.kt`).
