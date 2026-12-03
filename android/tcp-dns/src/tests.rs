use super::*;
use smoltcp::wire::IpAddress;

struct Link {
    server: Endpoint,
    client: Interface,
    device: Tunnel,
    sockets: SocketSet<'static>,
    resolver: IpAddress,
    now: i64,
}

impl Link {
    fn new(v6: bool) -> Self {
        let addresses = ["192.0.2.53", "2001:db8::53", "192.0.2.54", "2001:db8::54"]
            .map(|ip| ip.parse::<IpAddress>().unwrap());
        let source = if v6 { "2001:db8:1::1" } else { "198.51.100.1" }
            .parse()
            .unwrap();
        let mut device = Tunnel::default();
        let mut client =
            Interface::new(Config::new(HardwareAddress::Ip), &mut device, Instant::ZERO);
        client.update_ip_addrs(|ips| ips.push(IpCidr::new(source, 0)).unwrap());
        Self {
            server: Endpoint::new(addresses.to_vec(), 17),
            client,
            device,
            sockets: SocketSet::new(vec![]),
            resolver: addresses[if v6 { 3 } else { 2 }],
            now: 0,
        }
    }

    fn connect(&mut self, port: u16) -> SocketHandle {
        self.connect_to(port, DNS_PORT)
    }

    fn connect_to(&mut self, port: u16, destination_port: u16) -> SocketHandle {
        let mut socket = tcp::Socket::new(
            tcp::SocketBuffer::new(vec![0; 128 * 1024]),
            tcp::SocketBuffer::new(vec![0; 128 * 1024]),
        );
        socket
            .connect(
                self.client.context(),
                (self.resolver, destination_port),
                port,
            )
            .unwrap();
        self.sockets.add(socket)
    }

    fn socket(&mut self, handle: SocketHandle) -> &mut tcp::Socket<'static> {
        self.sockets.get_mut(handle)
    }

    fn step(&mut self) {
        self.deliver(|_| true);
    }

    fn deliver(&mut self, mut allow_reply: impl FnMut(&[u8]) -> bool) {
        self.now += 5;
        let clock = Instant::from_millis(self.now);
        self.client.poll(clock, &mut self.device, &mut self.sockets);
        while let Some(packet) = self.device.output.pop_front() {
            self.server.tick(Some(packet), self.now);
        }
        self.server.tick(None, self.now);
        while let Some(packet) = self.server.tunnel.output.pop_front() {
            if !allow_reply(&packet) {
                continue;
            }
            self.device.input = Some(packet);
            self.client.poll(clock, &mut self.device, &mut self.sockets);
        }
    }

    fn wait(&mut self, mut ready: impl FnMut(&mut Self) -> bool) {
        for _ in 0..3000 {
            if ready(self) {
                return;
            }
            self.step();
        }
        panic!("timed out at {} ms", self.now);
    }

    fn open(&mut self, port: u16) -> SocketHandle {
        let handle = self.connect(port);
        self.wait(|link| link.socket(handle).may_send());
        handle
    }

    fn send(&mut self, handle: SocketHandle, bytes: &[u8]) {
        assert_eq!(self.socket(handle).send_slice(bytes).unwrap(), bytes.len());
    }

    fn query(&mut self) -> (i64, Vec<u8>) {
        self.wait(|link| !link.server.queries.is_empty());
        self.server.queries.pop_front().unwrap()
    }

    fn receive(&mut self, handle: SocketHandle, len: usize) -> Vec<u8> {
        self.wait(|link| link.socket(handle).recv_queue() >= len);
        let mut data = vec![0; len];
        assert_eq!(self.socket(handle).recv_slice(&mut data).unwrap(), len);
        data
    }
}

fn framed(data: &[u8]) -> Vec<u8> {
    [(data.len() as u16).to_be_bytes().as_slice(), data].concat()
}

#[test]
fn split_prefix_and_pipelined_queries_return_ordered_complete_answers() {
    for v6 in [false, true] {
        let mut link = Link::new(v6);
        let conn = link.open(10001);
        let first = vec![1; 19];
        let second = vec![2; 27];
        let stream = [framed(&first), framed(&second)].concat();
        link.send(conn, &stream[..1]);
        link.step();
        assert!(link.server.queries.is_empty());
        link.send(conn, &stream[1..]);
        let (token, query) = link.query();
        assert_eq!(query, first);
        assert!(link.server.queries.is_empty());
        let answer = vec![3; u16::MAX as usize];
        link.server.answer(token, Some(answer.clone()));
        let (token2, query) = link.query();
        assert_ne!(token2, token);
        assert_eq!(query, second);
        link.server.answer(token2, Some(second.clone()));
        let expected = [framed(&answer), framed(&second)].concat();
        assert_eq!(link.receive(conn, expected.len()), expected);
    }
}

#[test]
fn lost_handshake_retransmits_and_full_size_query_survives_segmentation() {
    let mut link = Link::new(false);
    let conn = link.connect(10001);
    link.client
        .poll(Instant::ZERO, &mut link.device, &mut link.sockets);
    let syn = link.device.output.pop_front().unwrap();
    link.server.tick(Some(syn), 0);
    assert!(!link.server.tunnel.output.is_empty());
    link.server.tunnel.output.clear();
    link.wait(|link| link.socket(conn).may_send());
    assert_eq!(link.server.connections.len(), 1);
    let body = vec![7; u16::MAX as usize];
    link.send(conn, &framed(&body));
    link.client.poll(
        Instant::from_millis(link.now),
        &mut link.device,
        &mut link.sockets,
    );
    // Drop a data segment as well. Following segments reach the peer out of order.
    let data_index = link
        .device
        .output
        .iter()
        .position(|packet| {
            let ip = Ipv4Packet::new_checked(packet.as_slice()).unwrap();
            !TcpPacket::new_checked(ip.payload())
                .unwrap()
                .payload()
                .is_empty()
        })
        .unwrap();
    link.device.output.remove(data_index);
    assert_eq!(link.query().1, body);
}

#[test]
fn failed_query_and_stale_answers_stay_with_the_original_connection() {
    let mut link = Link::new(true);
    let conn = link.open(10001);
    let alive = link.open(10002);
    let body = vec![1; 19];
    link.send(conn, &framed(&body));
    let (old, _) = link.query();
    link.server.answer(old, None);
    link.wait(|link| link.socket(conn).state() == State::Closed);
    let new = link.open(10003);
    link.send(new, &framed(&body));
    let (fresh, _) = link.query();
    assert_ne!(fresh, old);
    link.server.answer(old, Some(vec![9; 25]));
    link.send(alive, &framed(&body));
    let (other, _) = link.query();
    link.server.answer(other, Some(body.clone()));
    assert_eq!(link.receive(alive, 21), framed(&body));
    assert_eq!(link.socket(new).recv_queue(), 0);
    link.server.answer(fresh, Some(body.clone()));
    assert_eq!(link.receive(new, 21), framed(&body));
}

#[test]
fn lost_response_segment_is_retransmitted_without_corrupting_the_answer() {
    let mut link = Link::new(true);
    let conn = link.open(10001);
    link.send(conn, &framed(&[5; 16]));
    let (token, _) = link.query();
    let reply: Vec<_> = (0..32_000).map(|i| (i % 251) as u8).collect();
    link.server.answer(token, Some(reply.clone()));
    let mut count = 0;
    for _ in 0..3000 {
        link.deliver(|packet| {
            let ip = Ipv6Packet::new_checked(packet).unwrap();
            if TcpPacket::new_checked(ip.payload())
                .unwrap()
                .payload()
                .is_empty()
            {
                return true;
            }
            count += 1;
            count != 2
        });
        if count >= 2 {
            break;
        }
    }
    assert!(count >= 2, "second response segment never reached the link");
    assert_eq!(link.receive(conn, reply.len() + 2), framed(&reply));
}

#[test]
fn destination_scope_capacity_and_idle_cleanup() {
    let mut link = Link::new(false);
    link.resolver = "192.0.2.99".parse().unwrap();
    link.connect(10000);
    for _ in 0..10 {
        link.step();
    }
    assert!(link.server.connections.is_empty());
    assert!(link.server.queries.is_empty());
    link.resolver = "192.0.2.53".parse().unwrap();
    link.connect_to(11001, 12345);
    for _ in 0..10 {
        link.step();
    }
    assert!(link.server.connections.is_empty());
    for i in 0..MAX_CONNECTIONS {
        link.open(10001 + i as u16);
    }
    let surplus = link.connect(11000);
    link.wait(|link| link.socket(surplus).state() == State::Closed);
    assert_eq!(link.server.connections.len(), MAX_CONNECTIONS);
    link.server.tick(None, link.now + IDLE_MS + 1);
    assert!(link.server.connections.is_empty());
}

#[test]
fn peer_can_finish_writing_before_the_reply_is_ready() {
    let mut link = Link::new(false);
    let conn = link.open(10001);
    let body = vec![1; 19];
    link.send(conn, &framed(&body));
    link.socket(conn).close();
    let (token, _) = link.query();
    link.server.answer(token, Some(body.clone()));
    assert_eq!(link.receive(conn, 21), framed(&body));
}
