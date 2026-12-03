#!/usr/bin/env python3
"""Receive one-line Android probe results on the emulator's host loopback."""

import argparse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import logging
import sys


LOG = logging.getLogger("android-dns-test")


class ReportHandler(BaseHTTPRequestHandler):
    timeout = 5

    def log_message(self, fmt, *args):
        pass  # Only validated reports go into the test log.

    def do_POST(self):
        if self.path != "/report":
            self.send_error(404)
            return
        if not self.headers.get("Content-Type") or self.headers.get_content_type() != "text/plain":
            self.send_error(415)
            return
        lengths = self.headers.get_all("Content-Length", [])
        if self.headers.get("Transfer-Encoding") or len(lengths) != 1:
            self.send_error(411)
            return
        length = lengths[0]
        if not length.isascii() or not length.isdecimal():
            self.send_error(400)
            return
        if len(length) > 4 or int(length) > 2048:
            self.send_error(413)
            return
        body = self.rfile.read(int(length))
        try:
            report = body.decode("utf-8").removesuffix("\n").removesuffix("\r")
        except UnicodeDecodeError:
            report = ""
        status = report.partition(" ")[0]
        if len(body) != int(length) or status not in ("PASS", "FAIL") or not report.isprintable():
            self.send_error(400)
            return
        LOG.info("%s", report)
        self.send_response(204)
        self.end_headers()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--log", help="also write the reports to this file (replaced on startup)")
    args = parser.parse_args()
    handlers = [logging.StreamHandler(sys.stdout)]
    if args.log:
        handlers.append(logging.FileHandler(args.log, mode="w", encoding="utf-8"))
    logging.basicConfig(level=logging.INFO, format="%(message)s", handlers=handlers)
    with ThreadingHTTPServer(("127.0.0.1", 17496), ReportHandler) as server:
        LOG.info("READY %s:%d", *server.server_address)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    main()
