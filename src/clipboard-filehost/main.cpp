// 每个文件清单由一个 STA 进程持有，管道内的序号仅对该清单有效。
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <cstdint>
#include <cstring>
#include <cstddef>
#include <string>
#include <vector>

namespace {
// 管道为字节流，读取完整的定长字段。
bool readAll(HANDLE pipe, void* buffer, DWORD left) {
    auto p = static_cast<BYTE*>(buffer);
    while (left) {
        DWORD n = 0;
        if (!ReadFile(pipe, p, left, &n, nullptr) || !n) return false;
        p += n;
        left -= n;
    }
    return true;
}

// 发送发布确认或单个 FileContents 索引。
bool sendIndex(HANDLE pipe, DWORD index) {
    DWORD n = 0;
    return WriteFile(pipe, &index, sizeof index, &n, nullptr) && n == sizeof index;
}

class Files final : public IDataObject {
    LONG refs = 1;
    HANDLE pipe;
    std::vector<FILEDESCRIPTORW> items;
    const CLIPFORMAT group = static_cast<CLIPFORMAT>(RegisterClipboardFormatW(CFSTR_FILEDESCRIPTORW));
    const CLIPFORMAT contents = static_cast<CLIPFORMAT>(RegisterClipboardFormatW(CFSTR_FILECONTENTS));
    bool busy = false;
    ULONGLONG lostAt = 0;

    // 仅在取内容时请求代理。等待期间允许 STA 处理窗口消息和剪贴板所有权变动。
    HRESULT stream(DWORD index, STGMEDIUM* medium) {
        /* 同一时刻只拉一路；并发索引让 Explorer 稍后重试，而不是中断整次粘贴。 */
        if (busy) return DV_E_LINDEX;
        busy = true;
        struct Reset { bool& flag; ~Reset() { flag = false; } } reset{busy};
        if (!sendIndex(pipe, index)) return E_ABORT;
        const auto end = GetTickCount64() + 92000;
        DWORD length = 0;
        for (;;) {
            DWORD available = 0;
            if (!PeekNamedPipe(pipe, nullptr, 0, nullptr, &available, nullptr) ||
                GetTickCount64() >= end || !stillOwner()) return E_ABORT;
            if (available >= sizeof length) break;
            MsgWaitForMultipleObjects(0, nullptr, FALSE, 10, QS_ALLINPUT);
            MSG msg;
            while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
                if (msg.message == WM_QUIT) {
                    PostQuitMessage(0);
                    return E_ABORT;
                }
                DispatchMessageW(&msg);
            }
        }
        if (!readAll(pipe, &length, sizeof length) || !length || length > 32767) return E_ABORT;
        std::wstring path(length, L'\0');
        if (!readAll(pipe, path.data(), length * sizeof(wchar_t))) return E_ABORT;
        HRESULT hr = SHCreateStreamOnFileEx(path.c_str(), STGM_READ | STGM_SHARE_DENY_WRITE,
                                            FILE_ATTRIBUTE_NORMAL, FALSE, nullptr, &medium->pstm);
        if (SUCCEEDED(hr)) medium->tymed = TYMED_ISTREAM;
        return hr;
    }

public:
    explicit Files(HANDLE channel) : pipe(channel) {}

    // 所有权短暂丢失时给 Explorer 的跨进程封送留出重试窗口，持续丢失才退出。
    bool stillOwner() {
        if (OleIsCurrentClipboard(this) == S_OK) {
            lostAt = 0;
            return true;
        }
        const auto now = GetTickCount64();
        if (!lostAt) lostAt = now;
        if (now - lostAt < 500) return true;
        PostQuitMessage(1);
        return false;
    }

    // 解码小端清单，文件时间采用 Windows FILETIME，零表示未提供。
    bool load() {
        DWORD count = 0;
        if (!group || !contents || !readAll(pipe, &count, sizeof count) || !count || count > 256)
            return false;
        items.resize(count);
        for (auto& item : items) {
            ULARGE_INTEGER size{};
            DWORD length = 0;
            if (!readAll(pipe, &size, sizeof size) ||
                !readAll(pipe, &item.ftLastWriteTime, sizeof(FILETIME)) ||
                !readAll(pipe, &length, sizeof length) || !length || length >= MAX_PATH ||
                !readAll(pipe, item.cFileName, length * sizeof(wchar_t))) return false;
            item.dwFlags = FD_UNICODE | FD_ATTRIBUTES | FD_FILESIZE | FD_PROGRESSUI;
            if (item.ftLastWriteTime.dwLowDateTime || item.ftLastWriteTime.dwHighDateTime)
                item.dwFlags |= FD_WRITESTIME;
            item.dwFileAttributes = FILE_ATTRIBUTE_NORMAL;
            item.nFileSizeHigh = size.HighPart;
            item.nFileSizeLow = size.LowPart;
        }
        return true;
    }

    // OLE 持有独立引用，主消息循环保留初始引用。
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (iid != IID_IUnknown && iid != IID_IDataObject) return E_NOINTERFACE;
        *out = static_cast<IDataObject*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG n = InterlockedDecrement(&refs);
        if (!n) delete this;
        return n;
    }

    // 格式探测和枚举绝不触发下载。
    HRESULT STDMETHODCALLTYPE QueryGetData(FORMATETC* f) override {
        if (!f) return E_POINTER;
        if (f->dwAspect != DVASPECT_CONTENT) return DV_E_DVASPECT;
        if (f->cfFormat == group) {
            if (f->lindex != -1) return DV_E_LINDEX;
            return (f->tymed & TYMED_HGLOBAL) ? S_OK : DV_E_TYMED;
        }
        if (f->cfFormat != contents) return DV_E_FORMATETC;
        if (f->lindex < -1 || f->lindex >= static_cast<LONG>(items.size())) return DV_E_LINDEX;
        return (f->tymed & TYMED_ISTREAM) ? S_OK : DV_E_TYMED;
    }

    // 清单按原顺序复制，内容按索引返回独立的只读流。
    HRESULT STDMETHODCALLTYPE GetData(FORMATETC* f, STGMEDIUM* out) override {
        if (!out) return E_POINTER;
        *out = {};
        HRESULT hr = QueryGetData(f);
        if (FAILED(hr)) return hr;
        if (f->cfFormat == contents) {
            if (f->lindex < 0) return DV_E_LINDEX;
            return stream(f->lindex, out);
        }
        const auto bytes = items.size() * sizeof(FILEDESCRIPTORW);
        HGLOBAL memory = GlobalAlloc(GMEM_MOVEABLE, offsetof(FILEGROUPDESCRIPTORW, fgd) + bytes);
        if (!memory) return E_OUTOFMEMORY;
        auto data = static_cast<FILEGROUPDESCRIPTORW*>(GlobalLock(memory));
        if (!data) {
            GlobalFree(memory);
            return E_OUTOFMEMORY;
        }
        data->cItems = static_cast<UINT>(items.size());
        std::memcpy(data->fgd, items.data(), bytes);
        GlobalUnlock(memory);
        out->tymed = TYMED_HGLOBAL;
        out->hGlobal = memory;
        return S_OK;
    }

    // 为每个文件枚举内容索引，OleGetClipboard 将索引 0 显示为通用索引 -1。
    HRESULT STDMETHODCALLTYPE EnumFormatEtc(DWORD direction, IEnumFORMATETC** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (direction != DATADIR_GET) return E_NOTIMPL;
        std::vector<FORMATETC> formats{{ group, nullptr, DVASPECT_CONTENT, -1, TYMED_HGLOBAL }};
        // OLE 代理按枚举中的 lindex 匹配跨进程 QueryGetData。
        for (LONG i = 0; i < static_cast<LONG>(items.size()); ++i)
            formats.push_back({ contents, nullptr, DVASPECT_CONTENT, i, TYMED_ISTREAM });
        return SHCreateStdEnumFmtEtc(static_cast<UINT>(formats.size()), formats.data(), out);
    }

    // 只读对象不支持写入或订阅。
    HRESULT STDMETHODCALLTYPE GetDataHere(FORMATETC*, STGMEDIUM*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetCanonicalFormatEtc(FORMATETC*, FORMATETC* out) override {
        if (out) out->ptd = nullptr;
        return E_NOTIMPL;
    }
    HRESULT STDMETHODCALLTYPE SetData(FORMATETC*, STGMEDIUM*, BOOL) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE DAdvise(FORMATETC*, DWORD, IAdviseSink*, DWORD*) override { return OLE_E_ADVISENOTSUPPORTED; }
    HRESULT STDMETHODCALLTYPE DUnadvise(DWORD) override { return OLE_E_ADVISENOTSUPPORTED; }
    HRESULT STDMETHODCALLTYPE EnumDAdvise(IEnumSTATDATA**) override { return OLE_E_ADVISENOTSUPPORTED; }
};

// 短暂占用时重试，剪贴板持续被替换或代理断开后退出，禁止 Flush 触发全量下载。
int publish(Files* files, HANDLE pipe) {
    if (!files->load()) return 1;
    HRESULT hr = E_FAIL;
    for (int attempt = 0; attempt < 10; ++attempt) {
        hr = OleSetClipboard(files);
        if (SUCCEEDED(hr)) break;
        Sleep(10);
    }
    if (FAILED(hr)) return 2;
    UINT_PTR timer = SetTimer(nullptr, 0, 100, nullptr);
    if (timer && sendIndex(pipe, MAXDWORD)) {
        MSG msg;
        while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
            if (msg.message == WM_TIMER && msg.wParam == timer &&
                (!files->stillOwner() ||
                 !PeekNamedPipe(pipe, nullptr, 0, nullptr, nullptr, nullptr))) break;
            DispatchMessageW(&msg);
        }
    }
    if (timer) KillTimer(nullptr, timer);
    if (OleIsCurrentClipboard(files) == S_OK) OleSetClipboard(nullptr);
    return 0;
}
} // namespace

// 仅连接代理传入的本机随机管道。
int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR args, int) {
    constexpr wchar_t prefix[] = LR"(\\.\pipe\InputLeapFileHost-)";
    if (wcsncmp(args, prefix, ARRAYSIZE(prefix) - 1) != 0) return 1;
    HANDLE pipe = CreateFileW(args, GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
                              SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, nullptr);
    if (pipe == INVALID_HANDLE_VALUE) return 1;
    if (FAILED(OleInitialize(nullptr))) {
        CloseHandle(pipe);
        return 1;
    }
    auto files = new Files(pipe);
    int result = publish(files, pipe);
    files->Release();
    OleUninitialize();
    CloseHandle(pipe);
    return result;
}
