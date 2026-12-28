package com.example.questvr.pc

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import org.json.JSONObject
import java.io.DataInputStream
import java.io.DataOutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * Cliente Android do Quest VR PC (protocolo v1, ver docs/PROTOCOLO.md).
 *
 * Kit de integracao para o QuestVR: copie esta classe para o projeto
 * Android e ligue os callbacks no renderizador existente:
 *  - onFrame(bitmap): desenhe o bitmap nos dois olhos (tela dividida).
 *  - sendHeadPose(...): chame a cada quadro com a pose do HeadTracker.
 *  - onStatus(texto): mostre no painel/dock.
 *
 * Sem dependencias externas: so java.net + org.json (ja vem no Android).
 */
class QuestVrPcClient(
    private val onFrame: (Bitmap) -> Unit,
    private val onStatus: (String) -> Unit,
    private val onMode: (String) -> Unit = {},
) {
    /** "flat" (tela plana) ou "immersive" (360). Ver docs/PROTOCOLO.md. */
    @Volatile var mode: String = "immersive"
        private set
    companion object {
        const val PROTOCOL_VERSION = 1
        const val DEFAULT_TCP_PORT = 7777
        const val DISCOVERY_PORT = 7778
        const val DISCOVERY_REQUEST = "QUESTVRPC_DISCOVER_V1"

        private const val TYPE_HELLO: Byte = 1
        private const val TYPE_WELCOME: Byte = 2
        private const val TYPE_VIDEO: Byte = 3
        private const val TYPE_HEAD_POSE: Byte = 4
        private const val TYPE_PING: Byte = 5
        private const val TYPE_PONG: Byte = 6
        private const val TYPE_CONTROL: Byte = 7
        private const val TYPE_BYE: Byte = 8
    }

    data class ServerInfo(val name: String, val host: String, val tcpPort: Int)

    @Volatile private var running = false
    private var socket: Socket? = null
    private var output: DataOutputStream? = null
    private var seq = 0L
    val connected: Boolean get() = running && socket?.isConnected == true

    /** Procura o PC na rede local (broadcast UDP). Bloqueia: chame fora da UI. */
    fun discover(timeoutMs: Int = 2000): ServerInfo? {
        DatagramSocket().use { udp ->
            udp.broadcast = true
            udp.soTimeout = timeoutMs
            val data = DISCOVERY_REQUEST.toByteArray(Charsets.UTF_8)
            udp.send(
                DatagramPacket(
                    data, data.size,
                    InetAddress.getByName("255.255.255.255"), DISCOVERY_PORT,
                ),
            )
            val buffer = ByteArray(2048)
            val reply = DatagramPacket(buffer, buffer.size)
            return try {
                udp.receive(reply)
                val json = JSONObject(String(reply.data, 0, reply.length, Charsets.UTF_8))
                ServerInfo(
                    name = json.optString("name", "PC"),
                    host = reply.address.hostAddress ?: json.optString("host"),
                    tcpPort = json.optInt("tcpPort", DEFAULT_TCP_PORT),
                )
            } catch (e: Exception) {
                null
            }
        }
    }

    /** Conecta (descoberta automatica se host for null) e le quadros em thread propria. */
    fun connect(host: String? = null, port: Int = DEFAULT_TCP_PORT, deviceName: String = "QuestVR") {
        disconnect()
        running = true
        Thread {
            try {
                val server = if (host == null) discover() else ServerInfo("PC", host, port)
                if (server == null) {
                    onStatus("PC nao encontrado. Confira se o Quest VR PC esta ligado na mesma rede.")
                    running = false
                    return@Thread
                }
                onStatus("Conectando em ${server.name} (${server.host}:${server.tcpPort})...")
                val s = Socket(server.host, server.tcpPort)
                s.tcpNoDelay = true
                socket = s
                output = DataOutputStream(s.getOutputStream().buffered())
                val input = DataInputStream(s.getInputStream().buffered())

                val hello = JSONObject()
                    .put("device", deviceName)
                    .put("protocol", PROTOCOL_VERSION)
                    .put("screenWidth", 2400)
                    .put("screenHeight", 1080)
                    .put("mode", mode)
                sendJson(TYPE_HELLO, hello)

                while (running) {
                    val type = input.readByte()
                    val length = readIntLe(input)
                    if (length < 0 || length > 8 * 1024 * 1024) break
                    val payload = ByteArray(length)
                    input.readFully(payload)
                    when (type) {
                        TYPE_WELCOME -> {
                            runCatching { JSONObject(String(payload, Charsets.UTF_8)) }
                                .getOrNull()?.optString("mode")
                                ?.takeIf { it == "flat" || it == "immersive" }
                                ?.let { mode = it; onMode(it) }
                            onStatus("Conectado ao PC. Bom jogo!")
                        }
                        TYPE_CONTROL -> {
                            val json = runCatching {
                                JSONObject(String(payload, Charsets.UTF_8))
                            }.getOrNull()
                            if (json?.optString("action") == "mode") {
                                json.optString("value")
                                    .takeIf { it == "flat" || it == "immersive" }
                                    ?.let { mode = it; onMode(it) }
                            }
                        }
                        TYPE_VIDEO -> decodeFrame(payload)?.let(onFrame)
                        TYPE_PING -> sendRaw(TYPE_PONG, payload)
                        TYPE_BYE -> break
                    }
                }
            } catch (e: Exception) {
                if (running) onStatus("Conexao encerrada: ${e.message}")
            } finally {
                running = false
            }
        }.apply { isDaemon = true; name = "questvr-pc-client" }.start()
    }

    /** Envie a cada quadro: quaternion + yaw/pitch/roll em graus. */
    fun sendHeadPose(qx: Float, qy: Float, qz: Float, qw: Float,
                     yawDeg: Float, pitchDeg: Float, rollDeg: Float) {
        if (!connected) return
        val json = JSONObject()
            .put("seq", ++seq)
            .put("timestampMs", System.currentTimeMillis())
            .put("qx", qx.toDouble()).put("qy", qy.toDouble())
            .put("qz", qz.toDouble()).put("qw", qw.toDouble())
            .put("yawDeg", yawDeg.toDouble())
            .put("pitchDeg", pitchDeg.toDouble())
            .put("rollDeg", rollDeg.toDouble())
        sendJson(TYPE_HEAD_POSE, json)
    }

    /** Troca Tela plana / 360 sem desconectar. */
    fun sendMode(newMode: String) {
        if (newMode != "flat" && newMode != "immersive") return
        mode = newMode
        if (connected) sendJson(
            TYPE_CONTROL,
            JSONObject().put("action", "mode").put("value", newMode)
        )
    }

    fun sendRecenter() {
        if (!connected) return
        sendJson(TYPE_CONTROL, JSONObject().put("action", "recenter"))
    }

    fun disconnect() {
        running = false
        try { if (connected) sendRaw(TYPE_BYE, ByteArray(0)) } catch (_: Exception) { }
        try { socket?.close() } catch (_: Exception) { }
        socket = null
        output = null
    }

    private fun decodeFrame(payload: ByteArray): Bitmap? {
        if (payload.size <= 12) return null
        // Cabecalho: [8B timestamp][2B largura][2B altura][JPEG]
        return BitmapFactory.decodeByteArray(payload, 12, payload.size - 12)
    }

    private fun readIntLe(input: DataInputStream): Int {
        val b = ByteArray(4)
        input.readFully(b)
        return ByteBuffer.wrap(b).order(ByteOrder.LITTLE_ENDIAN).int
    }

    @Synchronized
    private fun sendRaw(type: Byte, payload: ByteArray) {
        val out = output ?: return
        val header = ByteBuffer.allocate(5).order(ByteOrder.LITTLE_ENDIAN)
        header.put(type).putInt(payload.size)
        out.write(header.array())
        out.write(payload)
        out.flush()
    }

    private fun sendJson(type: Byte, json: JSONObject) =
        sendRaw(type, json.toString().toByteArray(Charsets.UTF_8))
}
