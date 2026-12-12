// 在隔离会话中作为外部粘贴应用验证真实 OLE 封送。
#include <windows.h>
#include <shlobj.h>
#include <algorithm>
#include <cstdio>
#include <string>

#define CHECK(expr) do { if (!(expr)) { std::fprintf(stderr, "failed at %d: %s\n", __LINE__, #expr); return 1; } } while (0)

// 读取单个流并验证索引、字节数、内容和初始偏移。
int readItem(IDataObject* object, FORMATETC format, LONG index) {
    format.lindex = index;
    STGMEDIUM medium{};
    HRESULT result = object->GetData(&format, &medium);
    if (FAILED(result)) std::fprintf(stderr, "GetData(%ld): %08lx\n", index, result);
    CHECK(result == S_OK && medium.tymed == TYMED_ISTREAM);
    BYTE buffer[65536];
    ULONG total = 0;
    for (;;) {
        ULONG n = 0;
        CHECK(SUCCEEDED(medium.pstm->Read(buffer, sizeof buffer, &n)));
        if (!n) break;
        CHECK(std::all_of(buffer, buffer + n, [index](BYTE b) { return b == index; }));
        total += n;
    }
    CHECK(total == static_cast<ULONG>(index * 73728));
    ReleaseStgMedium(&medium);
    return 0;
}

// 先查询描述符，再逆序粘贴两次，首个请求由测试代理模拟失败。
int main(int argc, char** argv) {
    CHECK(SUCCEEDED(OleInitialize(nullptr)));
    FORMATETC group{ static_cast<CLIPFORMAT>(RegisterClipboardFormatW(CFSTR_FILEDESCRIPTORW)),
                     nullptr, DVASPECT_CONTENT, -1, TYMED_HGLOBAL };
    FORMATETC content{ static_cast<CLIPFORMAT>(RegisterClipboardFormatW(CFSTR_FILECONTENTS)),
                       nullptr, DVASPECT_CONTENT, 0, TYMED_ISTREAM };
    IDataObject* object = nullptr;
    CHECK(OleGetClipboard(&object) == S_OK);
    STGMEDIUM medium{};
    CHECK(object->QueryGetData(&group) == S_OK);
    CHECK(object->GetData(&group, &medium) == S_OK && medium.tymed == TYMED_HGLOBAL);
    auto list = static_cast<FILEGROUPDESCRIPTORW*>(GlobalLock(medium.hGlobal));
    CHECK(list && list->cItems == 25);
    for (UINT i = 0; i < list->cItems; ++i) {
        auto& file = list->fgd[i];
        CHECK(file.cFileName == std::wstring(L"测试") + std::to_wstring(i) + (i % 2 ? L".txt" : L".bin"));
        CHECK((file.dwFlags & FD_FILESIZE) && file.nFileSizeLow == i * 73728 && !file.nFileSizeHigh);
        CHECK(file.dwFlags & FD_WRITESTIME);
    }
    GlobalUnlock(medium.hGlobal);
    ReleaseStgMedium(&medium);
    // 此系统的 OLE 代理把首项 0 枚举为 -1，实际 GetData 仍须逐项使用 0..24。
    for (LONG i = 0; i < 25; ++i) {
        content.lindex = i;
        if (i == 0 && object->QueryGetData(&content) == DV_E_FORMATETC) content.lindex = -1;
        CHECK(object->QueryGetData(&content) == S_OK);
    }
    content.lindex = 25;
    CHECK(FAILED(object->GetData(&content, &medium)));
    content.lindex = 0;
    CHECK(FAILED(object->GetData(&content, &medium)));
    if (argc == 1) {
        for (int pass = 0; pass < 2; ++pass)
            for (LONG index = 24; index >= 0; --index)
                CHECK(readItem(object, content, index) == 0);
    } else {
        CHECK(std::string(argv[1]) == "--interrupt");
    }
    object->Release();
    OleUninitialize();
    return 0;
}
