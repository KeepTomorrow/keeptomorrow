package app.keeptomorrow.filter

/** Decides what happens to each packet that enters the tunnel. */
class DnsFilter(@Volatile var blocklist: Blocklist, private val proxyHosts: () -> Set<String> = { emptySet() }) {

    sealed interface Decision {
        class Reply(val payload: ByteArray) : Decision
        data object Forward : Decision
        data object Drop : Decision
    }

    fun decide(query: ByteArray): Decision {
        val question = Dns.parseQuestion(query) ?: return Decision.Drop
        if (question.name == FIREFOX_DOH_CANARY || question.name in proxyHosts() || blocklist.isBlocked(question.name)) {
            return Decision.Reply(Dns.nxdomain(query, question))
        }
        return Decision.Forward
    }

    sealed interface Result {
        class Reply(val packet: ByteArray) : Result
        class Forward(val query: UdpPacket) : Result
        data object Drop : Result
    }

    fun handle(buf: ByteArray, len: Int): Result {
        val packet = Packets.parseUdp(buf, len)
        if (packet != null) {
            if (packet.dstPort != 53) return Result.Drop
            return when (val decision = decide(packet.payload)) {
                is Decision.Reply -> Result.Reply(Packets.reply(packet, decision.payload))
                Decision.Forward -> Result.Forward(packet)
                Decision.Drop -> Result.Drop
            }
        }
        return Packets.tcpReset(buf, len)?.let(Result::Reply) ?: Result.Drop
    }

    private companion object {
        /** Firefox turns off its built-in DNS-over-HTTPS when this name doesn't exist. */
        const val FIREFOX_DOH_CANARY = "use-application-dns.net"
    }
}
