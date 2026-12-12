#include "arch/Arch.h"
#include "base/EventQueue.h"
#include "base/EventTarget.h"
#include "base/Log.h"
#include "inputleap/PacketStreamFilter.h"
#include "inputleap/ProtocolUtil.h"
#include "inputleap/protocol_types.h"
#include "io/IStream.h"
#include "mt/Thread.h"
#include "server/ClientProxyUnknown.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <cstring>
#include <iomanip>
#include <iostream>
#include <memory>
#include <mutex>
#include <sstream>
#include <string>
#include <vector>

namespace {

class CaptureStream final : public inputleap::IStream {
public:
    void close() override { }

    std::uint32_t read(void* buffer, std::uint32_t size) override
    {
        const auto count = std::min<std::size_t>(size, incoming_.size());
        if (count != 0 && buffer != nullptr) {
            std::memcpy(buffer, incoming_.data(), count);
        }
        incoming_.erase(incoming_.begin(), incoming_.begin() + count);
        return static_cast<std::uint32_t>(count);
    }

    void write(const void* buffer, std::uint32_t size) override
    {
        const auto* bytes = static_cast<const std::uint8_t*>(buffer);
        bytes_.insert(bytes_.end(), bytes, bytes + size);
    }

    void flush() override { }
    void shutdownInput() override { }
    void shutdownOutput() override { }
    const inputleap::EventTarget* get_event_target() const override { return &target_; }
    bool isReady() const override { return !incoming_.empty(); }
    std::uint32_t getSize() const override { return static_cast<std::uint32_t>(incoming_.size()); }

    const std::vector<std::uint8_t>& bytes() const { return bytes_; }
    void clear() { bytes_.clear(); }
    void feed(std::initializer_list<std::uint8_t> bytes)
    {
        incoming_.insert(incoming_.end(), bytes);
    }

private:
    inputleap::EventTarget target_;
    std::vector<std::uint8_t> incoming_;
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

bool check(bool condition, const char* name)
{
    if (!condition) {
        std::cerr << "packet-filter check failed: " << name << '\n';
    }
    return condition;
}

void dispatch_upstream(inputleap::EventQueue& events, CaptureStream& stream,
                       inputleap::EventType type)
{
    const inputleap::Event event(type, stream.get_event_target());
    events.dispatchEvent(event);
}

bool verify_packet_filter(inputleap::EventQueue& events)
{
    auto capture = std::make_unique<CaptureStream>();
    auto* captured = capture.get();
    inputleap::PacketStreamFilter packets(&events, std::move(capture));

    int ready = 0;
    int formatErrors = 0;
    int shutdowns = 0;
    std::mutex eventMutex;
    std::condition_variable eventChanged;
    events.add_handler(inputleap::EventType::STREAM_INPUT_READY, packets.get_event_target(),
                       [&](const auto&) { ++ready; });
    events.add_handler(inputleap::EventType::STREAM_INPUT_FORMAT_ERROR, packets.get_event_target(),
                       [&](const auto&) {
                           std::lock_guard<std::mutex> lock(eventMutex);
                           ++formatErrors;
                           eventChanged.notify_all();
                       });
    events.add_handler(inputleap::EventType::STREAM_INPUT_SHUTDOWN, packets.get_event_target(),
                       [&](const auto&) {
                           std::lock_guard<std::mutex> lock(eventMutex);
                           ++shutdowns;
                           eventChanged.notify_all();
                       });

    bool valid = true;
    std::array<char, 4> payload{};

    captured->feed({0x00, 0x00});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    valid = check(!packets.isReady() && ready == 0, "partial header is not ready") && valid;

    captured->feed({0x00, 0x04, 'C', 'A'});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    valid = check(!packets.isReady() && ready == 0, "partial payload is not ready") && valid;

    captured->feed({'L', 'V'});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    valid = check(packets.isReady() && packets.getSize() == 4 && ready == 1,
                  "complete payload becomes ready once") && valid;
    valid = check(packets.read(payload.data(), 2) == 2 && packets.getSize() == 2,
                  "ready payload supports partial reads") && valid;
    valid = check(packets.read(payload.data() + 2, 2) == 2 &&
                  std::string(payload.data(), payload.size()) == "CALV",
                  "partial reads preserve payload") && valid;

    captured->feed({0x00, 0x00, 0x00, 0x04, 'C', 'A', 'L', 'V',
                    0x00, 0x00, 0x00, 0x04, 'C', 'N', 'O', 'P'});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    valid = check(ready == 2 && packets.read(payload.data(), 4) == 4 && packets.isReady(),
                  "multiple packets need one ready event") && valid;
    valid = check(packets.read(payload.data(), 4) == 4 &&
                  std::string(payload.data(), payload.size()) == "CNOP" && !packets.isReady(),
                  "next buffered header is parsed after drain") && valid;

    captured->feed({0x00, 0x00, 0x00, 0x00});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    valid = check(!packets.isReady() && ready == 2, "zero-length frame is not ready") && valid;

    captured->feed({0x00, 0x00, 0x00, 0x04, 'C', 'A'});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_SHUTDOWN);
    valid = check(!packets.isReady() && shutdowns == 0,
                  "shutdown waits behind partial payload") && valid;
    captured->feed({'L', 'V'});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    valid = check(packets.read(payload.data(), 4) == 4, "shutdown payload remains readable") && valid;
    {
        std::unique_lock<std::mutex> lock(eventMutex);
        valid = check(eventChanged.wait_for(lock, std::chrono::seconds(1),
                                            [&] { return shutdowns == 1; }),
                      "shutdown is delivered after drain") && valid;
    }

    captured->feed({0x00, 0x40, 0x00, 0x01});
    dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
    {
        std::unique_lock<std::mutex> lock(eventMutex);
        valid = check(eventChanged.wait_for(lock, std::chrono::seconds(1),
                                            [&] { return formatErrors == 1; }),
                      "oversized frame reports format error") && valid;
    }

    events.remove_handlers(packets.get_event_target());
    return valid;
}

bool verify_server_handshake(inputleap::EventQueue& events)
{
    auto* server = reinterpret_cast<inputleap::Server*>(static_cast<std::uintptr_t>(1));
    bool valid = true;

    {
        auto capture = std::make_unique<CaptureStream>();
        auto* captured = capture.get();
        auto packets = std::make_unique<inputleap::PacketStreamFilter>(&events, std::move(capture));
        inputleap::ClientProxyUnknown client(std::move(packets), 10.0, server, &events);
        captured->clear();
        captured->feed({0x00, 0x00, 0x00, 0x04, 'n', 'o', 'p', 'e'});
        dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
        valid = check(hex(captured->bytes()) == "00 00 00 04 45 42 41 44",
                      "bad hello replies EBAD") && valid;
    }

    {
        auto capture = std::make_unique<CaptureStream>();
        auto* captured = capture.get();
        auto packets = std::make_unique<inputleap::PacketStreamFilter>(&events, std::move(capture));
        inputleap::ClientProxyUnknown client(std::move(packets), 10.0, server, &events);
        captured->clear();
        captured->feed({0x00, 0x00, 0x00, 0x12,
                        'B', 'a', 'r', 'r', 'i', 'e', 'r',
                        0x00, 0x00, 0x00, 0x06,
                        0x00, 0x00, 0x00, 0x03, 'm', 'a', 'c'});
        dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
        valid = check(hex(captured->bytes()) ==
                      "00 00 00 08 45 49 43 56 00 01 00 06",
                      "invalid version replies EICV") && valid;
    }

    {
        auto capture = std::make_unique<CaptureStream>();
        auto* captured = capture.get();
        auto packets = std::make_unique<inputleap::PacketStreamFilter>(&events, std::move(capture));
        inputleap::ClientProxyUnknown client(std::move(packets), 10.0, server, &events);
        int successes = 0;
        std::mutex eventMutex;
        std::condition_variable eventChanged;
        events.add_handler(inputleap::EventType::CLIENT_PROXY_UNKNOWN_SUCCESS, &client,
                           [&](const auto&) {
                               std::lock_guard<std::mutex> lock(eventMutex);
                               ++successes;
                               eventChanged.notify_all();
                           });

        captured->clear();
        captured->feed({0x00, 0x00, 0x00, 0x12,
                        'B', 'a', 'r', 'r', 'i', 'e', 'r',
                        0x00, 0x01, 0x00, 0x06,
                        0x00, 0x00, 0x00, 0x03, 'm', 'a', 'c'});
        dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
        valid = check(hex(captured->bytes()) == "00 00 00 04 51 49 4e 46",
                      "version 1.6 requests client info") && valid;

        captured->clear();
        captured->feed({0x00, 0x00, 0x00, 0x12,
                        'D', 'I', 'N', 'F',
                        0x00, 0x00, 0x00, 0x00, 0x07, 0x80, 0x04, 0x38,
                        0x00, 0x00, 0x00, 0x64, 0x00, 0x64});
        dispatch_upstream(events, *captured, inputleap::EventType::STREAM_INPUT_READY);
        valid = check(hex(captured->bytes()) == "00 00 00 04 43 49 41 4b",
                      "valid client info is acknowledged") && valid;
        {
            std::unique_lock<std::mutex> lock(eventMutex);
            valid = check(eventChanged.wait_for(lock, std::chrono::seconds(1),
                                                [&] { return successes == 1; }),
                          "unknown proxy succeeds only after client info") && valid;
        }
        events.remove_handler(inputleap::EventType::CLIENT_PROXY_UNKNOWN_SUCCESS, &client);
    }

    return valid;
}

} // namespace

int main()
{
    inputleap::Arch arch;
    arch.init();
    inputleap::Log log;
    log.setFilter("ERROR");
    inputleap::EventQueue events;

    inputleap::Thread eventThread([&events] { events.loop(); });
    events.waitForReady();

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

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCNoop);
    valid = verify(*captured, "no-op", "00 00 00 04 43 4e 4f 50") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCClose);
    valid = verify(*captured, "close", "00 00 00 04 43 42 59 45") && valid;

    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgCEnter, -1, 0x1234, 0x01020304, 0x0005);
    valid = verify(*captured, "enter",
        "00 00 00 0e 43 49 4e 4e ff ff 12 34 01 02 03 04 00 05") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCLeave);
    valid = verify(*captured, "leave", "00 00 00 04 43 4f 55 54") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCClipboard, 2, 0x01020304);
    valid = verify(*captured, "clipboard-grabbed",
        "00 00 00 09 43 43 4c 50 02 01 02 03 04") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCScreenSaver, 1);
    valid = verify(*captured, "screensaver", "00 00 00 05 43 53 45 43 01") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCResetOptions);
    valid = verify(*captured, "reset-options", "00 00 00 04 43 52 4f 50") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCInfoAck);
    valid = verify(*captured, "info-ack", "00 00 00 04 43 49 41 4b") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgQInfo);
    valid = verify(*captured, "query-info", "00 00 00 04 51 49 4e 46") && valid;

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

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDMouseUp, 1);
    valid = verify(*captured, "mouse-up", "00 00 00 05 44 4d 55 50 01") && valid;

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

    const std::string empty;
    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDClipboard, 0, 0, inputleap::kDataEnd, &empty);
    valid = verify(*captured, "clipboard-empty",
        "00 00 00 0e 44 43 4c 50 00 00 00 00 00 03 00 00 00 00") && valid;

    inputleap::ProtocolUtil::writef(
        &packets, inputleap::kMsgDInfo, -1, 2, 3, 4, 5, 6, 7);
    valid = verify(*captured, "info",
        "00 00 00 12 44 49 4e 46 ff ff 00 02 00 03 00 04 00 05 00 06 00 07") && valid;

    std::vector<std::uint32_t> options{0x01020304, 0xffffffff};
    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDSetOptions, &options);
    valid = verify(*captured, "set-options",
        "00 00 00 10 44 53 4f 50 00 00 00 02 01 02 03 04 ff ff ff ff") && valid;

    const std::vector<std::uint32_t> emptyOptions;
    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgDSetOptions, &emptyOptions);
    valid = verify(*captured, "set-options-empty",
        "00 00 00 08 44 53 4f 50 00 00 00 00") && valid;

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

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgEBusy);
    valid = verify(*captured, "busy", "00 00 00 04 45 42 53 59") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgEUnknown);
    valid = verify(*captured, "unknown", "00 00 00 04 45 55 4e 4b") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgEBad);
    valid = verify(*captured, "bad", "00 00 00 04 45 42 41 44") && valid;

    inputleap::ProtocolUtil::writef(&packets, inputleap::kMsgCKeepAlive);
    valid = verify(*captured, "keep-alive",
        "00 00 00 04 43 41 4c 56") && valid;

    valid = verify_packet_filter(events) && valid;
    valid = verify_server_handshake(events) && valid;

    events.add_event(inputleap::EventType::QUIT);
    valid = check(eventThread.wait(), "event queue thread exits") && valid;

    return valid ? 0 : 1;
}
