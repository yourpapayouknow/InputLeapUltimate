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

    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDKeyDown, 0x0041, 0x0003, 0x001e);

    const std::string actual = hex(captured->bytes());
    const std::string expected = "00 00 00 0a 44 4b 44 4e 00 41 00 03 00 1e";
    std::cout << "dkdn=" << actual << '\n';
    if (actual != expected) {
        std::cerr << "expected=" << expected << '\n';
        return 1;
    }
    return 0;
}
