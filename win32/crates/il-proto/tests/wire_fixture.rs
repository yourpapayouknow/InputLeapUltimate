use il_proto::{Message, PacketStreamFilter, ProtocolError};

fn decode_hex(value: &str) -> Vec<u8> {
    let hex: Vec<u8> = value
        .bytes()
        .filter(|byte| !byte.is_ascii_whitespace())
        .collect();
    assert_eq!(hex.len() % 2, 0, "odd hex length");
    hex.chunks(2)
        .map(|pair| {
            let text = std::str::from_utf8(pair).unwrap();
            u8::from_str_radix(text, 16).unwrap()
        })
        .collect()
}

#[test]
fn fixtures_roundtrip_byte_exact() {
    let fixture = include_str!("../../../../fixtures/control-wire.txt");
    let mut count = 0;
    for line in fixture.lines().filter(|line| !line.trim().is_empty()) {
        let (name, hex) = line.split_once('=').expect("fixture line must contain '='");
        let expected = decode_hex(hex);
        let mut filter = PacketStreamFilter::new();
        filter.append(&expected);
        let payload = filter
            .pop_next_packet()
            .unwrap_or_else(|error| panic!("{name}: filter error: {error}"))
            .unwrap_or_else(|| panic!("{name}: no packet"));
        assert_eq!(payload, expected[4..], "{name}: payload mismatch");
        let message =
            Message::decode(&payload).unwrap_or_else(|error| panic!("{name}: decode: {error}"));
        assert_eq!(
            message.encode_framed(),
            expected,
            "{name}: re-encode mismatch"
        );
        count += 1;
    }
    assert_eq!(count, 31, "unexpected fixture count");
}

#[test]
fn packet_filter_handles_fragmentation() {
    let framed = Message::MouseMove { x: 10, y: 20 }.encode_framed();
    let mut filter = PacketStreamFilter::new();
    filter.append(&framed[..2]);
    assert!(filter.pop_next_packet().unwrap().is_none());
    filter.append(&framed[2..6]);
    assert!(filter.pop_next_packet().unwrap().is_none());
    filter.append(&framed[6..]);
    let payload = filter.pop_next_packet().unwrap().unwrap();
    assert_eq!(
        Message::decode(&payload).unwrap(),
        Message::MouseMove { x: 10, y: 20 }
    );
}

#[test]
fn packet_filter_rejects_oversize_frame() {
    let mut filter = PacketStreamFilter::new();
    filter.append(&(il_proto::MAX_MESSAGE_LENGTH + 1).to_be_bytes());
    assert_eq!(
        filter.pop_next_packet(),
        Err(ProtocolError::InvalidMessageLength(
            il_proto::MAX_MESSAGE_LENGTH + 1
        ))
    );
}
