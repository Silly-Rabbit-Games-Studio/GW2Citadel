#include <windows.h>
#include <oleauto.h>
#include <roapi.h>
#include <d3d11.h>
#include <dwmapi.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Globalization.h>
#include <winrt/Windows.Graphics.Imaging.h>
#include <winrt/Windows.Media.Ocr.h>
#include <winrt/Windows.Storage.Streams.h>
#include <string>
#include <algorithm>
#include <chrono>
#include <vector>

#pragma comment(lib, "d3d11.lib")
#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "user32.lib")

namespace {
using namespace winrt;
using namespace winrt::Windows::Graphics;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;

struct Apartment {
    HRESULT result = RoInitialize(RO_INIT_MULTITHREADED);
    ~Apartment() { if (SUCCEEDED(result)) RoUninitialize(); }
};

bool sameSize(const RECT& bounds, const SizeInt32& size) {
    return bounds.right - bounds.left == size.Width && bounds.bottom - bounds.top == size.Height;
}

// At small in-game font sizes OCR can miss subject words and digits entirely.
// Scale just the selected rows with bilinear filtering before recognition.
std::vector<uint8_t> enlargeChat(const uint8_t* input, int width, int height) {
    std::vector<uint8_t> result(size_t(width) * height * 16);
    for (int y = 0; y < height * 2; ++y) {
        int y0 = (std::max)(0, (y - 1) / 2);
        int y1 = (std::min)(height - 1, (y + 1) / 2);
        int wy = (y & 1) ? 1 : 3;
        for (int x = 0; x < width * 2; ++x) {
            int x0 = (std::max)(0, (x - 1) / 2);
            int x1 = (std::min)(width - 1, (x + 1) / 2);
            int wx = (x & 1) ? 1 : 3;
            auto dest = result.data() + (y * width * 2 + x) * 4;
            for (int c = 0; c < 3; ++c) {
                int top = input[(y0 * width + x0) * 4 + c] * (4 - wx) + input[(y0 * width + x1) * 4 + c] * wx;
                int bottom = input[(y1 * width + x0) * 4 + c] * (4 - wx) + input[(y1 * width + x1) * 4 + c] * wx;
                dest[c] = uint8_t((top * (4 - wy) + bottom * wy + 8) / 16);
            }
            dest[3] = 255;
        }
    }
    return result;
}

struct WindowCapture {
    HWND window;
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> context;
    Direct3D11::IDirect3DDevice projected{nullptr};
    GraphicsCaptureItem item{nullptr};
    Direct3D11CaptureFramePool pool{nullptr};
    GraphicsCaptureSession session{nullptr};
    SizeInt32 size{};

    explicit WindowCapture(HWND target) : window(target) {
        if (!GraphicsCaptureSession::IsSupported()) throw_hresult(E_NOTIMPL);
        check_hresult(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
            device.put(), nullptr, context.put()));
        auto dxgi = device.as<IDXGIDevice>();
        com_ptr<::IInspectable> inspectable;
        check_hresult(CreateDirect3D11DeviceFromDXGIDevice(dxgi.get(), inspectable.put()));
        projected = inspectable.as<Direct3D11::IDirect3DDevice>();
        auto interop = get_activation_factory<GraphicsCaptureItem, IGraphicsCaptureItemInterop>();
        check_hresult(interop->CreateForWindow(window, guid_of<GraphicsCaptureItem>(), put_abi(item)));
        size = item.Size();
        pool = Direct3D11CaptureFramePool::CreateFreeThreaded(projected,
            DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, size);
        session = pool.CreateCaptureSession(item);
        if (auto options = session.try_as<IGraphicsCaptureSession2>()) options.IsCursorCaptureEnabled(false);
#ifdef NTDDI_WIN11_GE
        if (auto options = session.try_as<IGraphicsCaptureSession5>())
            options.MinUpdateInterval(std::chrono::milliseconds(250));
#endif
        session.StartCapture();
    }

    ~WindowCapture() {
        try { if (session) session.Close(); } catch (...) {}
        try { if (pool) pool.Close(); } catch (...) {}
    }

    HRESULT read(int x, int y, int width, int height, uint8_t* pixels, bool firstFrame) {
        if (GetForegroundWindow() != window || IsIconic(window) || !IsWindowVisible(window)) return E_ACCESSDENIED;
        RECT client;
        if (!GetClientRect(window, &client) || x < 0 || y < 0 ||
            x > client.right - width || y > client.bottom - height) return E_BOUNDS;
        Direct3D11CaptureFrame frame{nullptr};
        const auto deadline = GetTickCount64() + (firstFrame ? 350 : 0);
        for (;;) {
            frame = pool.TryGetNextFrame();
            if (frame || GetTickCount64() >= deadline) break;
            if (GetForegroundWindow() != window) return E_ACCESSDENIED;
            Sleep(10);
        }
        if (!frame) return S_FALSE; // a still window can produce no new frame
        if (auto newer = pool.TryGetNextFrame()) frame = std::move(newer);
        const auto current = frame.ContentSize();
        if (current.Width != size.Width || current.Height != size.Height) {
            frame.Close();
            pool.Recreate(projected, DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, current);
            size = current;
            return HRESULT_FROM_WIN32(ERROR_RETRY);
        }
        RECT bounds{};
        POINT origin{};
        if (!sameSize(client, current)) {
            // WGC uses the visible window frame. Some window styles include
            // the resize border instead. Match the delivered dimensions before mapping.
            if ((FAILED(DwmGetWindowAttribute(window, DWMWA_EXTENDED_FRAME_BOUNDS, &bounds, sizeof bounds))
                || !sameSize(bounds, current)) && (!GetWindowRect(window, &bounds) || !sameSize(bounds, current)))
                return E_BOUNDS;
            if (!ClientToScreen(window, &origin)) return E_BOUNDS;
            x += origin.x - bounds.left;
            y += origin.y - bounds.top;
        }
        if (x < 0 || y < 0 || x > current.Width - width || y > current.Height - height) return E_BOUNDS;
        auto access = frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
        com_ptr<ID3D11Texture2D> source;
        check_hresult(access->GetInterface(__uuidof(ID3D11Texture2D), source.put_void()));
        D3D11_TEXTURE2D_DESC desc{};
        source->GetDesc(&desc);
        if (UINT(x + width) > desc.Width || UINT(y + height) > desc.Height) return E_BOUNDS;
        desc.Width = width; desc.Height = height;
        desc.Usage = D3D11_USAGE_STAGING;
        desc.BindFlags = desc.MiscFlags = 0;
        desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        com_ptr<ID3D11Texture2D> crop;
        check_hresult(device->CreateTexture2D(&desc, nullptr, crop.put()));
        const D3D11_BOX box{UINT(x), UINT(y), 0, UINT(x + width), UINT(y + height), 1};
        context->CopySubresourceRegion(crop.get(), 0, 0, 0, 0, source.get(), 0, &box);
        D3D11_MAPPED_SUBRESOURCE mapped{};
        // Never block the meter indefinitely on a busy graphics driver.
        HRESULT hr;
        const auto mapDeadline = GetTickCount64() + 200;
        do {
            hr = context->Map(crop.get(), 0, D3D11_MAP_READ, D3D11_MAP_FLAG_DO_NOT_WAIT, &mapped);
            if (hr != DXGI_ERROR_WAS_STILL_DRAWING || GetTickCount64() >= mapDeadline) break;
            context->Flush();
            Sleep(2);
        } while (true);
        check_hresult(hr);
        for (int row = 0; row < height; ++row)
            memcpy(pixels + row * width * 4, static_cast<const uint8_t*>(mapped.pData) + row * mapped.RowPitch, width * 4);
        context->Unmap(crop.get(), 0);
        return GetForegroundWindow() == window ? S_OK : E_ACCESSDENIED;
    }
};
}

extern "C" __declspec(dllexport) HRESULT __stdcall OpenGameCapture(HWND window, void** handle) noexcept {
    if (!handle) return E_POINTER;
    *handle = nullptr;
    if (!window || window != GetForegroundWindow()) return E_ACCESSDENIED;
    Apartment apartment;
    if (FAILED(apartment.result)) return apartment.result;
    try { *handle = new WindowCapture(window); return S_OK; }
    catch (...) { return winrt::to_hresult(); }
}

extern "C" __declspec(dllexport) HRESULT __stdcall ReadGameCapture(void* handle, int x, int y,
    int width, int height, uint8_t* pixels, int firstFrame) noexcept {
    if (!handle || !pixels || width < 32 || width > 3072 || height < 12 || height > 1536) return E_INVALIDARG;
    Apartment apartment;
    if (FAILED(apartment.result)) return apartment.result;
    try { return static_cast<WindowCapture*>(handle)->read(x, y, width, height, pixels, firstFrame != 0); }
    catch (...) { return winrt::to_hresult(); }
}

extern "C" __declspec(dllexport) void __stdcall CloseGameCapture(void* handle) noexcept {
    Apartment apartment;
    delete static_cast<WindowCapture*>(handle);
}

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
        std::vector<uint8_t> enlarged;
        if (width <= 1400 && height <= 384 && width * 2 <= maxDimension && height * 2 <= maxDimension) {
            enlarged = enlargeChat(pixels, width, height);
            pixels = enlarged.data();
            width *= 2;
            height *= 2;
        }
        Storage::Streams::DataWriter writer;
        writer.WriteBytes({pixels, pixels + width * height * 4});
        const auto bitmap = SoftwareBitmap::CreateCopyFromBuffer(writer.DetachBuffer(),
            BitmapPixelFormat::Bgra8, width, height, BitmapAlphaMode::Ignore);
        auto recognition = engine.RecognizeAsync(bitmap);
        if (recognition.wait_for(std::chrono::seconds(3)) == Foundation::AsyncStatus::Started) {
            recognition.Cancel();
            return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
        }
        const auto result = recognition.GetResults();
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
