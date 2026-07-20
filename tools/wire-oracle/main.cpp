#include "arch/Arch.h"
#include "base/EventQueue.h"
#include "base/EventTarget.h"
#include "base/Log.h"
#include "inputleap/PacketStreamFilter.h"
#include "inputleap/ProtocolUtil.h"
#include "inputleap/protocol_types.h"
#include "io/IStream.h"

#include <cstdint>
#include <iomanip>
#include <iostream>
#include <memory>
#include <sstream>
#include <string>
#include <vector>

namespace {

class CaptureStream final : public inputleap::IStream {
public:
    void close() override { }
    std::uint32_t read(void*, std::uint32_t) override { return 0; }

    void write(const void* buffer, std::uint32_t size) override
    {
        const auto* bytes = static_cast<const std::uint8_t*>(buffer);
        bytes_.insert(bytes_.end(), bytes, bytes + size);
    }

    void flush() override { }
    void shutdownInput() override { }
    void shutdownOutput() override { }
    const inputleap::EventTarget* get_event_target() const override { return &target_; }
    bool isReady() const override { return false; }
    std::uint32_t getSize() const override { return 0; }

    const std::vector<std::uint8_t>& bytes() const { return bytes_; }
    void clear() { bytes_.clear(); }

private:
    inputleap::EventTarget target_;
    std::vector<std::uint8_t> bytes_;
};

std::string hex(const std::vector<std::uint8_t>& bytes)
{
    std::ostringstream output;
    output << std::hex << std::setfill('0');
    for (std::size_t index = 0; index < bytes.size(); ++index) {
        if (index != 0) {
            output << ' ';
        }
        output << std::setw(2) << static_cast<unsigned>(bytes[index]);
    }
    return output.str();
}

bool verify(CaptureStream& stream, const char* name, const char* expected)
{
    const std::string actual = hex(stream.bytes());
    stream.clear();
    std::cout << name << '=' << actual << '\n';
    if (actual == expected) {
        return true;
    }
    std::cerr << name << " expected=" << expected << '\n';
    return false;
}

} // namespace

int main()
{
    inputleap::Arch arch;
    arch.init();
    inputleap::Log log;
    inputleap::EventQueue events;

    auto capture = std::make_unique<CaptureStream>();
    auto* captured = capture.get();
    inputleap::PacketStreamFilter packets(&events, std::move(capture));

    bool valid = true;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgHello, 1, 6);
    valid = verify(*captured, "hello",
        "00 00 00 0b 42 61 72 72 69 65 72 00 01 00 06") && valid;

    const std::string name = "mac";
    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgHelloBack, 1, 6, &name);
    valid = verify(*captured, "hello-back",
        "00 00 00 12 42 61 72 72 69 65 72 00 01 00 06 00 00 00 03 6d 61 63") && valid;

    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgCEnter, -1, 0x1234, 0x01020304, 0x0005);
    valid = verify(*captured, "enter",
        "00 00 00 0e 43 49 4e 4e ff ff 12 34 01 02 03 04 00 05") && valid;

    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDKeyDown, 0x0041, 0x0003, 0x001e);
    valid = verify(*captured, "key-down",
        "00 00 00 0a 44 4b 44 4e 00 41 00 03 00 1e") && valid;

    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDKeyRepeat, 0x0041, 0x0003, 2, 0x001e);
    valid = verify(*captured, "key-repeat",
        "00 00 00 0c 44 4b 52 50 00 41 00 03 00 02 00 1e") && valid;

    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDKeyUp, 0x0041, 0x0003, 0x001e);
    valid = verify(*captured, "key-up",
        "00 00 00 0a 44 4b 55 50 00 41 00 03 00 1e") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDMouseDown, 1);
    valid = verify(*captured, "mouse-down",
        "00 00 00 05 44 4d 44 4e 01") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDMouseMove, -2, 0x0102);
    valid = verify(*captured, "mouse-move",
        "00 00 00 08 44 4d 4d 56 ff fe 01 02") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDMouseRelMove, -3, 4);
    valid = verify(*captured, "mouse-relative",
        "00 00 00 08 44 4d 52 4d ff fd 00 04") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDMouseWheel, 120, -120);
    valid = verify(*captured, "mouse-wheel",
        "00 00 00 08 44 4d 57 4d 00 78 ff 88") && valid;

    const std::string clipboard = "ab";
    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDClipboard, 1, 0x01020304, inputleap::kDataStart,
        &clipboard);
    valid = verify(*captured, "clipboard",
        "00 00 00 10 44 43 4c 50 01 01 02 03 04 01 00 00 00 02 61 62") && valid;

    std::vector<std::uint32_t> options{0x01020304, 0xffffffff};
    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDSetOptions, &options);
    valid = verify(*captured, "set-options",
        "00 00 00 10 44 53 4f 50 00 00 00 02 01 02 03 04 ff ff ff ff") && valid;

    const std::string file = "xyz";
    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDFileTransfer, inputleap::kDataStart, &file);
    valid = verify(*captured, "file-transfer",
        "00 00 00 0c 44 46 54 52 01 00 00 00 03 78 79 7a") && valid;

    const std::string drag = "a\nb";
    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDDragInfo, 2, &drag);
    valid = verify(*captured, "drag-info",
        "00 00 00 0d 44 44 52 47 00 02 00 00 00 03 61 0a 62") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgEIncompatible, 1, 5);
    valid = verify(*captured, "incompatible",
        "00 00 00 08 45 49 43 56 00 01 00 05") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCKeepAlive);
    valid = verify(*captured, "keep-alive",
        "00 00 00 04 43 41 4c 56") && valid;

    return valid ? 0 : 1;
}
