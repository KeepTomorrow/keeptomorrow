package app.keeptomorrow.filter

/** Decides what happens to each packet that enters the tunnel. */
class DnsFilter(@Volatile var blocklist: Blocklist) {

    sealed interface Result {
        class Reply(val packet: ByteArray) : Result
        class Forward(val query: UdpPacket) : Result
        data object Drop : Result
    }

    fun handle(buf: ByteArray, len: Int): Result {
        val packet = Packets.parseUdp(buf, len) ?: return Result.Drop
        if (packet.dstPort != 53) return Result.Drop
        val question = Dns.parseQuestion(packet.payload) ?: return Result.Drop
        if (question.name == FIREFOX_DOH_CANARY || blocklist.isBlocked(question.name)) {
            return Result.Reply(Packets.reply(packet, Dns.nxdomain(packet.payload, question)))
        }
        return Result.Forward(packet)
    }

    private companion object {
        /** Firefox turns off its built-in DNS-over-HTTPS when this name doesn't exist. */
        const val FIREFOX_DOH_CANARY = "use-application-dns.net"
    }
}
