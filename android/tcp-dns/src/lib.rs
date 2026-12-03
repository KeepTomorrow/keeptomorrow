mod binding;
mod device;

use device::Tunnel;
use smoltcp::iface::{Config, Interface, SocketHandle, SocketSet};
use smoltcp::socket::tcp::{self, State};
use smoltcp::time::{Duration, Instant};
use smoltcp::wire::{
    HardwareAddress, IpAddress, IpCidr, IpEndpoint, IpProtocol, Ipv4Packet, Ipv6Packet, TcpPacket,
};
use std::collections::VecDeque;

const DNS_PORT: u16 = 53;
const MAX_CONNECTIONS: usize = 16;
const IDLE_MS: i64 = 30_000;

struct Segment {
    local: IpEndpoint,
    remote: IpEndpoint,
    new_connection: bool,
}

impl Segment {
    fn parse(packet: &[u8]) -> Option<Self> {
        fn tcp(src: IpAddress, dst: IpAddress, data: &[u8]) -> Option<Segment> {
            let segment = TcpPacket::new_checked(data).ok()?;
            (segment.dst_port() == DNS_PORT).then(|| Segment {
                local: IpEndpoint::new(dst, DNS_PORT),
                remote: IpEndpoint::new(src, segment.src_port()),
                new_connection: segment.syn() && !segment.ack() && !segment.rst(),
            })
        }
        match packet.first()? >> 4 {
            4 => {
                let ip = Ipv4Packet::new_checked(packet).ok()?;
                if ip.next_header() != IpProtocol::Tcp || ip.more_frags() || ip.frag_offset() != 0 {
                    return None;
                }
                tcp(ip.src_addr().into(), ip.dst_addr().into(), ip.payload())
            }
            6 => {
                let ip = Ipv6Packet::new_checked(packet).ok()?;
                if ip.next_header() != IpProtocol::Tcp {
                    return None;
                }
                tcp(ip.src_addr().into(), ip.dst_addr().into(), ip.payload())
            }
            _ => None,
        }
    }
}

enum Request {
    Ready,
    Waiting(i64),
    Sending { frame: Vec<u8>, offset: usize },
}

struct Connection {
    socket: SocketHandle,
    last_active: i64,
    request: Request,
}

struct Endpoint {
    addresses: Vec<IpAddress>,
    interface: Interface,
    tunnel: Tunnel,
    sockets: SocketSet<'static>,
    connections: Vec<Connection>,
    queries: VecDeque<(i64, Vec<u8>)>,
    next_token: i64,
}

impl Endpoint {
    fn new(addresses: Vec<IpAddress>, random_seed: u64) -> Self {
        let mut tunnel = Tunnel::default();
        let mut config = Config::new(HardwareAddress::Ip);
        config.random_seed = random_seed;
        let mut interface = Interface::new(config, &mut tunnel, Instant::ZERO);
        // The TUN is point-to-point. The stack needs a return route for either client family.
        // Only packets for the configured resolver addresses are admitted in receive().
        for v4 in [true, false] {
            if let Some(&address) = addresses
                .iter()
                .find(|a| matches!(a, IpAddress::Ipv4(_)) == v4)
            {
                let prefix = if v4 { 32 } else { 128 };
                interface.update_ip_addrs(|ips| ips.push(IpCidr::new(address, prefix)).unwrap());
                match address {
                    IpAddress::Ipv4(ip) => {
                        interface.routes_mut().add_default_ipv4_route(ip).unwrap()
                    }
                    IpAddress::Ipv6(ip) => {
                        interface.routes_mut().add_default_ipv6_route(ip).unwrap()
                    }
                };
            }
        }
        interface.set_any_ip(true);
        Self {
            addresses,
            interface,
            tunnel,
            sockets: SocketSet::new(vec![]),
            connections: vec![],
            queries: VecDeque::new(),
            next_token: 1,
        }
    }

    fn receive(&mut self, packet: Vec<u8>, now: i64) {
        let Some(segment) = Segment::parse(&packet) else {
            return;
        };
        if !self.addresses.contains(&segment.local.addr) {
            return;
        }
        let existing = self.connections.iter_mut().find(|conn| {
            let socket = self.sockets.get::<tcp::Socket>(conn.socket);
            socket.local_endpoint() == Some(segment.local)
                && socket.remote_endpoint() == Some(segment.remote)
        });
        if let Some(conn) = existing {
            conn.last_active = now;
        } else if segment.new_connection && self.connections.len() < MAX_CONNECTIONS {
            // Room for the entire length-prefixed frame, including a scaled receive window.
            let mut socket = tcp::Socket::new(
                tcp::SocketBuffer::new(vec![0; 66 * 1024]),
                tcp::SocketBuffer::new(vec![0; 16 * 1024]),
            );
            socket.set_timeout(Some(Duration::from_millis(IDLE_MS as u64)));
            socket.set_congestion_control(tcp::CongestionControl::Reno);
            socket.listen(segment.local).unwrap();
            let handle = self.sockets.add(socket);
            self.connections.push(Connection {
                socket: handle,
                last_active: now,
                request: Request::Ready,
            });
        }
        self.tunnel.input = Some(packet);
    }

    fn tick(&mut self, packet: Option<Vec<u8>>, now: i64) -> i32 {
        let clock = Instant::from_millis(now);
        if let Some(packet) = packet {
            self.receive(packet, now);
        }
        self.interface
            .poll(clock, &mut self.tunnel, &mut self.sockets);
        let mut immediate = false;
        for conn in &mut self.connections {
            let socket = self.sockets.get_mut::<tcp::Socket>(conn.socket);
            if now - conn.last_active >= IDLE_MS {
                socket.abort();
                continue;
            }
            if !matches!(socket.state(), State::Established | State::CloseWait) {
                continue;
            }
            if let Request::Sending { frame, offset } = &mut conn.request
                && socket.can_send()
            {
                *offset += socket.send_slice(&frame[*offset..]).unwrap();
                if *offset == frame.len() {
                    conn.request = Request::Ready;
                }
            }
            if !matches!(conn.request, Request::Ready) {
                continue;
            }
            if let Some(query) = read_frame(socket) {
                let token = self.next_token;
                self.next_token = self
                    .next_token
                    .checked_add(1)
                    .expect("DNS query IDs exhausted");
                conn.request = Request::Waiting(token);
                self.queries.push_back((token, query));
            } else if socket.state() == State::CloseWait {
                socket.close();
            }
        }
        self.interface
            .poll(clock, &mut self.tunnel, &mut self.sockets);
        self.connections.retain(|conn| {
            let socket = self.sockets.get::<tcp::Socket>(conn.socket);
            if matches!(socket.state(), State::Closed | State::Listen) {
                self.sockets.remove(conn.socket);
                return false;
            }
            if matches!(conn.request, Request::Sending { .. }) && socket.can_send() {
                immediate = true;
            }
            true
        });
        if immediate {
            return 0;
        }
        self.interface
            .poll_delay(clock, &self.sockets)
            .map_or(1000, |d| d.total_millis().min(1000) as i32)
    }

    fn answer(&mut self, token: i64, data: Option<Vec<u8>>) {
        let Some(conn) = self
            .connections
            .iter_mut()
            .find(|conn| matches!(conn.request, Request::Waiting(t) if t == token))
        else {
            return;
        };
        let Some(data) = data.filter(|data| (12..=u16::MAX as usize).contains(&data.len())) else {
            self.sockets.get_mut::<tcp::Socket>(conn.socket).abort();
            conn.request = Request::Ready;
            return;
        };
        let mut frame = Vec::with_capacity(data.len() + 2);
        frame.extend_from_slice(&(data.len() as u16).to_be_bytes());
        frame.extend_from_slice(&data);
        conn.request = Request::Sending { frame, offset: 0 };
    }
}

fn read_frame(socket: &mut tcp::Socket) -> Option<Vec<u8>> {
    let mut prefix = [0; 2];
    if socket.peek_slice(&mut prefix).ok()? != 2 {
        return None;
    }
    let len = u16::from_be_bytes(prefix) as usize;
    if len < 12 {
        socket.abort();
        return None;
    }
    if socket.recv_queue() < len + 2 {
        return None;
    }
    let mut query = vec![0; len];
    socket.recv_slice(&mut prefix).unwrap();
    socket.recv_slice(&mut query).unwrap();
    Some(query)
}

#[cfg(test)]
mod tests;
