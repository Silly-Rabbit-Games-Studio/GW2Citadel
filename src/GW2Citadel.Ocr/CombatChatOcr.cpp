#include <windows.h>
#include <oleauto.h>
#include <roapi.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Globalization.h>
#include <winrt/Windows.Graphics.Imaging.h>
#include <winrt/Windows.Media.Ocr.h>
#include <winrt/Windows.Storage.Streams.h>
#include <string>

// The caller supplies only the selected combat-chat crop. No file or network I/O.
extern "C" __declspec(dllexport) HRESULT __stdcall RecognizeCombatChat(
    const uint8_t* pixels, int width, int height, BSTR* lines) noexcept
{
    if (!lines) return E_POINTER;
    *lines = nullptr;
    if (!pixels || width < 1 || height < 1 || width > 3072 || height > 1536) return E_INVALIDARG;
    const HRESULT init = RoInitialize(RO_INIT_MULTITHREADED);
    if (FAILED(init)) return init;
    struct Uninitialize { ~Uninitialize() { RoUninitialize(); } } uninitialize;
    try
    {
        using namespace winrt::Windows;
        using namespace Graphics::Imaging;
        const auto engine = Media::Ocr::OcrEngine::TryCreateFromLanguage(Globalization::Language(L"en-US"));
        if (!engine) return HRESULT_FROM_WIN32(ERROR_RESOURCE_LANG_NOT_FOUND);
        const auto maxDimension = Media::Ocr::OcrEngine::MaxImageDimension();
        if (width > maxDimension || height > maxDimension) return E_INVALIDARG;
        Storage::Streams::DataWriter writer;
        writer.WriteBytes({pixels, pixels + width * height * 4});
        const auto bitmap = SoftwareBitmap::CreateCopyFromBuffer(writer.DetachBuffer(),
            BitmapPixelFormat::Bgra8, width, height, BitmapAlphaMode::Ignore);
        const auto result = engine.RecognizeAsync(bitmap).get();
        std::wstring text;
        for (const auto& line : result.Lines())
        {
            if (!text.empty()) text.push_back(L'\n');
            text.append(line.Text());
        }
        *lines = SysAllocStringLen(text.data(), static_cast<UINT>(text.size()));
        return *lines ? S_OK : E_OUTOFMEMORY;
    }
    catch (...) { return winrt::to_hresult(); }
}
