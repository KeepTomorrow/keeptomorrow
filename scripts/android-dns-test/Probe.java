package app.keeptomorrow.dnstest;

import android.app.Activity;
import android.app.Instrumentation;
import android.net.ConnectivityManager;
import android.net.NetworkCapabilities;
import android.os.Bundle;
import android.os.SystemClock;
import android.util.Log;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;

/** A regular, VPN-eligible app talking to KeepTomorrow's two DNS addresses. */
public final class Probe extends Instrumentation {
    private static final int TIMEOUT_MS = 10000;
    private String family;
    private String stage = "probe configuration";
    private boolean awaitVpn, report;

    @Override public void onCreate(Bundle args) {
        super.onCreate(args);
        family = args == null ? "both" : args.getString("family", "both");
        awaitVpn = args != null && Boolean.parseBoolean(args.getString("awaitVpn"));
        report = args != null && Boolean.parseBoolean(args.getString("report"));
        start();
    }

    @Override public void onStart() {
        Bundle result = new Bundle();
        int code = Activity.RESULT_OK;
        String reportLine = "PASS";
        try {
            check(family.equals("both") || family.equals("4") || family.equals("6"),
                    "family must be 4, 6, or both");
            if (awaitVpn) awaitVpn();
            if (!family.equals("6")) runFamily("10.111.222.2");
            if (!family.equals("4")) runFamily("fd00:6262:6262::2");
            result.putString("result", "PASS");
        } catch (Exception e) {
            code = Activity.RESULT_CANCELED;
            reportLine = "FAIL " + stage + " " + e.toString().replaceAll("[\\r\\n]", " ");
            result.putString("result", "FAIL");
            result.putString("stream", stage + "\n" + Log.getStackTraceString(e));
        }
        if (report) {
            try {
                postReport(reportLine);
            } catch (IOException e) {
                code = Activity.RESULT_CANCELED;
                result.putString("result", "FAIL");
                result.putString("stream", reportLine + "\nReport delivery failed: " + e);
            }
        }
        finish(code, result);
    }

    private void awaitVpn() throws Exception {
        running("VPN", "waiting for the tunnel and synthetic DNS");
        ConnectivityManager manager = getTargetContext().getSystemService(ConnectivityManager.class);
        long deadline = SystemClock.elapsedRealtime() + 240000;
        String address = family.equals("6") ? "fd00:6262:6262::2" : "10.111.222.2";
        InetSocketAddress dns = new InetSocketAddress(InetAddress.getByName(address), 53);
        Query ready = new Query(100, "allowed.test", 1);
        byte[] expected = InetAddress.getByName("192.0.2.42").getAddress();
        while (SystemClock.elapsedRealtime() < deadline) {
            NetworkCapabilities caps = manager.getNetworkCapabilities(manager.getActiveNetwork());
            if (caps != null && caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) {
                try {
                    ready.verify(udp(dns, ready, 1000), 0, false, expected);
                    return;
                } catch (SocketTimeoutException e) {
                    // The VPN opens its tunnel before its lists finish loading.
                }
            }
            Thread.sleep(250);
        }
        throw new IOException("VPN did not provide synthetic DNS within four minutes");
    }

    private static void postReport(String line) throws IOException {
        HttpURLConnection conn = (HttpURLConnection) new URL("http://10.0.2.2:17496/report").openConnection();
        try {
            conn.setInstanceFollowRedirects(false);
            conn.setConnectTimeout(TIMEOUT_MS);
            conn.setReadTimeout(TIMEOUT_MS);
            conn.setRequestMethod("POST");
            conn.setRequestProperty("Content-Type", "text/plain; charset=utf-8");
            conn.setDoOutput(true);
            byte[] body = line.getBytes(StandardCharsets.UTF_8);
            conn.setFixedLengthStreamingMode(body.length);
            try (OutputStream out = conn.getOutputStream()) {
                out.write(body);
            }
            int status = conn.getResponseCode();
            check(status == 204, "report endpoint returned HTTP " + status);
        } finally {
            conn.disconnect();
        }
    }

    private void running(String address, String test) {
        stage = address + " " + test;
        Bundle progress = new Bundle();
        progress.putString("stream", stage + "\n");
        sendStatus(1, progress);
    }

    private void runFamily(String address) throws Exception {
        InetSocketAddress dns = new InetSocketAddress(InetAddress.getByName(address), 53);
        Query blocked = new Query(101, "use-application-dns.net", 1);
        Query a = new Query(102, "allowed.test", 1);
        Query aaaa = new Query(103, "allowed.test", 28);
        Query large = new Query(104, "large.test", 16);
        byte[] v4 = InetAddress.getByName("192.0.2.42").getAddress();
        byte[] v6 = InetAddress.getByName("2001:db8::42").getAddress();

        running(address, "UDP blocked and allowed answers");
        blocked.verify(udp(dns, blocked, TIMEOUT_MS), 3, false, null);
        a.verify(udp(dns, a, TIMEOUT_MS), 0, false, v4);
        aaaa.verify(udp(dns, aaaa, TIMEOUT_MS), 0, false, v6);
        running(address, "UDP truncated TXT");
        large.verify(udp(dns, large, TIMEOUT_MS), 0, true, null);

        running(address, "TCP blocked answer with split prefix and body");
        try (Socket socket = new Socket()) {
            socket.setTcpNoDelay(true);
            socket.connect(dns, TIMEOUT_MS);
            socket.setSoTimeout(TIMEOUT_MS);
            OutputStream out = socket.getOutputStream();
            DataInputStream in = new DataInputStream(socket.getInputStream());
            byte[] frame = blocked.frame();
            out.write(frame, 0, 1);
            Thread.sleep(100);
            out.write(frame, 1, 8);
            Thread.sleep(100);
            out.write(frame, 9, frame.length - 9);
            blocked.verify(readFrame(in), 3, false, null);

            running(address, "TCP two pipelined address questions in one write");
            ByteArrayOutputStream both = new ByteArrayOutputStream();
            both.write(a.frame());
            both.write(aaaa.frame());
            out.write(both.toByteArray());
            byte[] first = readFrame(in);
            byte[] second = readFrame(in);
            int firstId = ((first[0] & 255) << 8) | (first[1] & 255);
            if (firstId == a.id) {
                a.verify(first, 0, false, v4);
                aaaa.verify(second, 0, false, v6);
            } else {
                aaaa.verify(first, 0, false, v6);
                a.verify(second, 0, false, v4);
            }

            running(address, "TCP complete TXT after truncated UDP");
            out.write(large.frame());
            byte[] response = readFrame(in);
            check(response.length > 1500, "expected TXT response exceeding 1500 bytes");
            large.verify(response, 0, false, null);
        }
        running(address, "TCP allowed address on a fresh connection");
        try (Socket socket = new Socket()) {
            socket.connect(dns, TIMEOUT_MS);
            socket.setSoTimeout(TIMEOUT_MS);
            socket.getOutputStream().write(a.frame());
            a.verify(readFrame(new DataInputStream(socket.getInputStream())), 0, false, v4);
        }
    }

    private static byte[] udp(InetSocketAddress dns, Query q, int timeout) throws IOException {
        try (DatagramSocket socket = new DatagramSocket()) {
            socket.connect(dns);
            socket.setSoTimeout(timeout);
            socket.send(new DatagramPacket(q.wire, q.wire.length));
            byte[] data = new byte[65535];
            DatagramPacket reply = new DatagramPacket(data, data.length);
            socket.receive(reply);
            return Arrays.copyOf(data, reply.getLength());
        }
    }

    private static byte[] readFrame(DataInputStream in) throws IOException {
        int size = in.readUnsignedShort();
        check(size >= 12, "undersized DNS frame: " + size);
        byte[] wire = new byte[size];
        in.readFully(wire);
        return wire;
    }

    private static final class Query {
        final int id, type;
        final String name;
        final byte[] wire;

        Query(int id, String name, int type) throws IOException {
            this.id = id;
            this.name = name;
            this.type = type;
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            DataOutputStream out = new DataOutputStream(bytes);
            out.writeShort(id);
            out.writeShort(0x0100); // Recursion desired.
            out.writeShort(1);
            out.write(new byte[6]);
            for (String label : name.split("\\.")) {
                byte[] chars = label.getBytes(StandardCharsets.US_ASCII);
                out.writeByte(chars.length);
                out.write(chars);
            }
            out.writeByte(0);
            out.writeShort(type);
            out.writeShort(1);
            wire = bytes.toByteArray();
        }

        byte[] frame() throws IOException {
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            DataOutputStream out = new DataOutputStream(bytes);
            out.writeShort(wire.length);
            out.write(wire);
            return bytes.toByteArray();
        }

        void verify(byte[] data, int rcode, boolean truncated, byte[] expected) throws IOException {
            DataInputStream in = new DataInputStream(new ByteArrayInputStream(data));
            check(in.readUnsignedShort() == id, name + " wrong transaction ID");
            int flags = in.readUnsignedShort();
            check((flags & 0x800f) == (0x8000 | rcode), name + " response flags " + flags);
            check(((flags & 0x0200) != 0) == truncated, name + " wrong truncation flag");
            check(in.readUnsignedShort() == 1, name + " wrong question count");
            int answers = in.readUnsignedShort();
            in.readInt(); // Authority and additional record counts.
            byte[] question = new byte[wire.length - 12];
            in.readFully(question);
            check(Arrays.equals(question, Arrays.copyOfRange(wire, 12, wire.length)),
                    name + " wrong echoed question");
            if (rcode == 3 || truncated) {
                check(answers == 0, name + " expected empty answer section");
                return;
            }
            check(answers > 0, name + " missing answer");
            for (int i = 0; i < answers; i++) {
                skipName(in);
                check(in.readUnsignedShort() == type && in.readUnsignedShort() == 1,
                        name + " wrong answer type or class");
                in.readInt(); // TTL.
                byte[] rdata = new byte[in.readUnsignedShort()];
                in.readFully(rdata);
                if (expected != null) check(Arrays.equals(rdata, expected), name + " wrong address");
            }
            check(in.available() == 0, name + " unexpected trailing response data");
        }
    }

    private static void skipName(DataInputStream in) throws IOException {
        int len;
        while ((len = in.readUnsignedByte()) != 0) {
            if ((len & 0xc0) == 0xc0) {
                in.readUnsignedByte();
                return;
            }
            check(len <= 63 && in.skipBytes(len) == len, "invalid answer name");
        }
    }

    private static void check(boolean ok, String message) throws IOException {
        if (!ok) throw new IOException(message);
    }
}
