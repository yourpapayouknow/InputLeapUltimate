use crate::{ProtocolError, MAX_MESSAGE_LENGTH, MAX_STRING_LENGTH};

pub struct ProtocolReader<'a> {
    data: &'a [u8],
    offset: usize,
}

impl<'a> ProtocolReader<'a> {
    pub fn new(data: &'a [u8]) -> Self {
        Self { data, offset: 0 }
    }

    pub fn bytes_remaining(&self) -> usize {
        self.data.len() - self.offset
    }

    pub fn read_u8(&mut self) -> Result<u8, ProtocolError> {
        Ok(self.read_raw(1)?[0])
    }

    pub fn read_u16(&mut self) -> Result<u16, ProtocolError> {
        let bytes = self.read_raw(2)?;
        Ok(u16::from_be_bytes([bytes[0], bytes[1]]))
    }

    pub fn read_i16(&mut self) -> Result<i16, ProtocolError> {
        Ok(self.read_u16()? as i16)
    }

    pub fn read_u32(&mut self) -> Result<u32, ProtocolError> {
        let bytes = self.read_raw(4)?;
        Ok(u32::from_be_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]))
    }

    pub fn read_raw(&mut self, count: usize) -> Result<&'a [u8], ProtocolError> {
        let end = self
            .offset
            .checked_add(count)
            .ok_or(ProtocolError::EndOfStream)?;
        if end > self.data.len() {
            return Err(ProtocolError::EndOfStream);
        }
        let value = &self.data[self.offset..end];
        self.offset = end;
        Ok(value)
    }

    pub fn read_string(&mut self) -> Result<String, ProtocolError> {
        let length = self.read_u32()?;
        if length > MAX_STRING_LENGTH {
            return Err(ProtocolError::StringTooLong(length));
        }
        let bytes = self.read_raw(length as usize)?;
        String::from_utf8(bytes.to_vec()).map_err(|_| ProtocolError::InvalidUtf8)
    }

    pub fn read_data(&mut self, maximum: u32) -> Result<Vec<u8>, ProtocolError> {
        let length = self.read_u32()?;
        if length > maximum {
            return Err(ProtocolError::ListTooLong(length));
        }
        Ok(self.read_raw(length as usize)?.to_vec())
    }
}

#[derive(Default)]
pub struct ProtocolWriter {
    data: Vec<u8>,
}

impl ProtocolWriter {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn data(self) -> Vec<u8> {
        self.data
    }

    pub fn write_u8(&mut self, value: u8) {
        self.data.push(value);
    }

    pub fn write_u16(&mut self, value: u16) {
        self.data.extend_from_slice(&value.to_be_bytes());
    }

    pub fn write_i16(&mut self, value: i16) {
        self.write_u16(value as u16);
    }

    pub fn write_u32(&mut self, value: u32) {
        self.data.extend_from_slice(&value.to_be_bytes());
    }

    pub fn write_string(&mut self, value: &str) {
        self.write_u32(value.len() as u32);
        self.data.extend_from_slice(value.as_bytes());
    }

    pub fn write_data(&mut self, value: &[u8]) {
        self.write_u32(value.len() as u32);
        self.data.extend_from_slice(value);
    }

    pub fn write_raw(&mut self, value: &[u8]) {
        self.data.extend_from_slice(value);
    }
}

pub struct PacketStreamFilter {
    buffer: Vec<u8>,
}

impl Default for PacketStreamFilter {
    fn default() -> Self {
        Self::new()
    }
}

impl PacketStreamFilter {
    pub fn new() -> Self {
        Self { buffer: Vec::new() }
    }

    pub fn append(&mut self, data: &[u8]) {
        self.buffer.extend_from_slice(data);
    }

    pub fn pop_next_packet(&mut self) -> Result<Option<Vec<u8>>, ProtocolError> {
        if self.buffer.len() < 4 {
            return Ok(None);
        }
        let length = u32::from_be_bytes([
            self.buffer[0],
            self.buffer[1],
            self.buffer[2],
            self.buffer[3],
        ]);
        if length > MAX_MESSAGE_LENGTH {
            return Err(ProtocolError::InvalidMessageLength(length));
        }
        let total = 4usize + length as usize;
        if self.buffer.len() < total {
            return Ok(None);
        }
        let payload = self.buffer[4..total].to_vec();
        self.buffer.drain(..total);
        Ok(Some(payload))
    }

    pub fn reset(&mut self) {
        self.buffer.clear();
    }
}

pub fn frame_payload(payload: &[u8]) -> Vec<u8> {
    let mut framed = Vec::with_capacity(4 + payload.len());
    framed.extend_from_slice(&(payload.len() as u32).to_be_bytes());
    framed.extend_from_slice(payload);
    framed
}
