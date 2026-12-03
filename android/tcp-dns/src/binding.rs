use crate::{Endpoint, device::MTU};
use jni::errors::Result;
use jni::objects::{JByteArray, JLongArray, JObject, JString};
use jni::{Env, NativeMethod, native_method};
use std::collections::BTreeMap;
use std::sync::atomic::{AtomicI64, Ordering};
use std::sync::{LazyLock, Mutex};

static ENDPOINTS: LazyLock<Mutex<BTreeMap<i64, Endpoint>>> = LazyLock::new(Mutex::default);
static NEXT_ID: AtomicI64 = AtomicI64::new(1);

macro_rules! export {
    ($($signature:tt)*) => {
        const _: NativeMethod = native_method! {
            java_type = "app.keeptomorrow.filter.TcpDnsEndpoint",
            extern fn $($signature)*,
        };
    };
}

export!(native_open(addresses: JString, seed: long) -> long);
fn native_open(env: &mut Env, _: JObject, addresses: JString, seed: i64) -> Result<i64> {
    let text = addresses.try_to_string(env)?;
    let addresses: Option<Vec<_>> = text.lines().map(|line| line.parse().ok()).collect();
    let Some(addresses) = addresses.filter(|ips| !ips.is_empty()) else {
        return Ok(0);
    };
    let id = NEXT_ID.fetch_add(1, Ordering::Relaxed);
    ENDPOINTS
        .lock()
        .unwrap()
        .insert(id, Endpoint::new(addresses, seed as u64));
    Ok(id)
}

export!(native_tick(handle: long, packet: [byte], length: int, now: long) -> int);
fn native_tick(
    env: &mut Env,
    _: JObject,
    handle: i64,
    packet: JByteArray,
    length: i32,
    now: i64,
) -> Result<i32> {
    let packet = if length > 0 && length as usize <= MTU && !packet.is_null() {
        let mut bytes = env.convert_byte_array(&packet)?;
        bytes.truncate(length as usize);
        Some(bytes)
    } else {
        None
    };
    let mut endpoints = ENDPOINTS.lock().unwrap();
    Ok(endpoints
        .get_mut(&handle)
        .map_or(1000, |endpoint| endpoint.tick(packet, now)))
}

export!(native_event(handle: long, token: [long]) -> [byte]);
fn native_event<'a>(
    env: &mut Env<'a>,
    _: JObject,
    handle: i64,
    token: JLongArray,
) -> Result<JByteArray<'a>> {
    let event = {
        let mut endpoints = ENDPOINTS.lock().unwrap();
        let Some(endpoint) = endpoints.get_mut(&handle) else {
            return Ok(JByteArray::null());
        };
        endpoint
            .tunnel
            .output
            .pop_front()
            .map(|packet| (0, packet))
            .or_else(|| endpoint.queries.pop_front())
    };
    if let Some((id, bytes)) = event {
        token.set_region(env, 0, &[id])?;
        env.byte_array_from_slice(&bytes)
    } else {
        Ok(JByteArray::null())
    }
}

export!(native_answer(handle: long, token: long, payload: [byte]) -> void);
fn native_answer(
    env: &mut Env,
    _: JObject,
    handle: i64,
    token: i64,
    payload: JByteArray,
) -> Result<()> {
    let bytes = if payload.is_null() || payload.len(env)? > u16::MAX as usize {
        None
    } else {
        Some(env.convert_byte_array(&payload)?)
    };
    if let Some(endpoint) = ENDPOINTS.lock().unwrap().get_mut(&handle) {
        endpoint.answer(token, bytes);
    }
    Ok(())
}

export!(native_close(handle: long) -> void);
fn native_close(_: &mut Env, _: JObject, handle: i64) -> Result<()> {
    ENDPOINTS.lock().unwrap().remove(&handle);
    Ok(())
}
