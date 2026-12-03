#!/usr/bin/env python3
"""Loopback-only DNS fixture for the Android emulator. All answers are synthetic."""

import argparse
import logging
import socket
import socketserver
import struct
import sys
import threading


LOG = logging.getLogger("android-dns-test")
LOOPBACK = "127.0.0.1"
TYPES = {1: "A", 16: "TXT", 28: "AAAA"}
LARGE_TXT = (bytes([250]) + b"x" * 250) * 8


def answer(query, transport):
    if len(query) < 12:
        return None
    ident, flags, questions = struct.unpack_from("!HHH", query)
    if flags & 0xF800 or questions != 1:
        return None

    labels = []
    pos = 12
    while pos < len(query):
        size = query[pos]
        pos += 1
        if size == 0:
            break
        if size > 63 or pos + size >= len(query) or pos + size - 12 >= 255:
            return None
        labels.append(query[pos:pos + size].lower())
        pos += size
    else:
        return None
    if pos + 4 > len(query):
        return None
    qtype, qclass = struct.unpack_from("!HH", query, pos)
    question = query[12:pos + 4]
    reply_flags = 0x8400 | (flags & 0x0100)  # Authoritative answer; echo RD.
    rdata = b""
    type_name = TYPES.get(qtype, str(qtype))
    if labels == [b"allowed", b"test"]:
        LOG.info("%s allowed.test %s", transport, type_name)
        if qclass == 1 and qtype == 1:
            rdata = socket.inet_pton(socket.AF_INET, "192.0.2.42")
        elif qclass == 1 and qtype == 28:
            rdata = socket.inet_pton(socket.AF_INET6, "2001:db8::42")
    elif labels == [b"large", b"test"]:
        LOG.info("%s large.test %s", transport, type_name)
        if qclass == 1 and qtype == 16:
            if transport == "UDP":
                reply_flags |= 0x0200  # Truncated; the client should retry over TCP.
            else:
                rdata = LARGE_TXT
    else:
        if labels == [b"use-application-dns", b"net"]:
            LOG.info("LEAK %s use-application-dns.net %s", transport, type_name)
        reply_flags |= 3  # NXDOMAIN

    header = struct.pack("!6H", ident, reply_flags, 1, int(bool(rdata)), 0, 0)
    if rdata:
        rr = struct.pack("!HHHIH", 0xC00C, qtype, 1, 0, len(rdata)) + rdata
        return header + question + rr
    return header + question


class UdpHandler(socketserver.BaseRequestHandler):
    def handle(self):
        query, sock = self.request
        response = answer(query, "UDP")
        if response is not None:
            sock.sendto(response, self.client_address)


class TcpHandler(socketserver.StreamRequestHandler):
    def handle(self):
        self.request.settimeout(10)
        try:
            while True:
                prefix = self.rfile.read(2)
                if len(prefix) != 2:
                    return
                size, = struct.unpack("!H", prefix)
                query = self.rfile.read(size)
                if len(query) != size:
                    return
                response = answer(query, "TCP")
                if response is None:
                    return
                self.request.sendall(struct.pack("!H", len(response)) + response)
        except (ConnectionError, socket.timeout):
            return


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=0, help="UDP and TCP port (default: ephemeral)")
    parser.add_argument("--log", help="also write the fixture log to this file (replaced on startup)")
    args = parser.parse_args()
    if not 0 <= args.port <= 65535:
        parser.error("--port must be between 0 and 65535")
    handlers = [logging.StreamHandler(sys.stdout)]
    if args.log:
        handlers.append(logging.FileHandler(args.log, mode="w", encoding="utf-8"))
    logging.basicConfig(level=logging.INFO, format="%(message)s", handlers=handlers)

    with socketserver.ThreadingTCPServer((LOOPBACK, args.port), TcpHandler) as tcp:
        tcp.daemon_threads = True
        with socketserver.UDPServer(tcp.server_address, UdpHandler) as udp:
            threading.Thread(target=tcp.serve_forever, daemon=True).start()
            LOG.info("READY %s:%d", *tcp.server_address)
            try:
                udp.serve_forever()
            except KeyboardInterrupt:
                pass
            finally:
                tcp.shutdown()


if __name__ == "__main__":
    main()
