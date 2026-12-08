// GPU-only window acquisition and fit/pad resize. No monitor capture entry point.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <d3d11.h>
#include <d3d11_4.h>
#include <dxgi.h>
#include <d2d1_1.h>
#include <d2d1_1helper.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Metadata.h>
#include <winrt/Windows.Security.Authorization.AppCapabilityAccess.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <winrt/Windows.Graphics.DirectX.h>
#include <algorithm>
#include <cstring>
#include <memory>
using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;

namespace {
thread_local HRESULT lastCaptureError=S_OK;
thread_local int captureStage=0;
struct Apartment {
    Apartment() { captureStage=1; check_hresult(RoInitialize(RO_INIT_MULTITHREADED)); }
    ~Apartment() { RoUninitialize(); }
};
void HardwareDevice(com_ptr<ID3D11Device>& device, com_ptr<ID3D11DeviceContext>& context) {
    check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,
        D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,device.put(),nullptr,context.put()));
    // WGC owns a free-threaded frame pool; protect the immediate context shared with capture.
    if(auto multithread=context.try_as<ID3D11Multithread>())multithread->SetMultithreadProtected(TRUE);
}
bool ValidSize(int w,int h) {return (w==1280&&h==720)||(w==1920&&h==1080);}
bool SourceSize(int w,int h) {return w>=16&&h>=16&&w<=4096&&h<=4096;}
int Age(winrt::Windows::Foundation::TimeSpan timestamp) {
    LARGE_INTEGER now{},freq{};
    if(!QueryPerformanceCounter(&now)||!QueryPerformanceFrequency(&freq)||freq.QuadPart<=0)return 1000;
    auto delta=static_cast<long double>(now.QuadPart)*10000000.0L/freq.QuadPart-timestamp.count();
    if(delta<0||delta>1800000.0L)return 1000;
    return static_cast<int>(delta/10000.0L);
}
struct Capture {
    Apartment apartment;
    HWND hwnd;
    int w,h;
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID2D1Factory1> factory;
    com_ptr<ID2D1Device> d2device;
    com_ptr<ID2D1DeviceContext> d2context;
    com_ptr<ID3D11Texture2D> target,staging,source;
    com_ptr<ID2D1Bitmap1> targetBitmap,sourceBitmap;
    IDirect3DDevice runtime{nullptr};
    GraphicsCaptureItem item{nullptr};
    Direct3D11CaptureFramePool pool{nullptr};
    GraphicsCaptureSession session{nullptr};
    winrt::Windows::Graphics::SizeInt32 sourceSize{};
    Capture(HWND window,int width,int height,bool borderless=false):hwnd(window),w(width),h(height) {
        if(!ValidSize(w,h)||!IsWindow(hwnd)||!GraphicsCaptureSession::IsSupported())throw hresult_error(E_INVALIDARG);
        captureStage=2; HardwareDevice(device,context);
        captureStage=3; auto dxgi=device.as<IDXGIDevice>();
        com_ptr<::IInspectable> inspect;
        captureStage=4; check_hresult(CreateDirect3D11DeviceFromDXGIDevice(dxgi.get(),inspect.put()));
        captureStage=5; runtime=inspect.as<IDirect3DDevice>();
        captureStage=6; check_hresult(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,factory.put()));
        captureStage=7; check_hresult(factory->CreateDevice(dxgi.get(),d2device.put()));
        captureStage=8; check_hresult(d2device->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE,d2context.put()));
        d2context->SetUnitMode(D2D1_UNIT_MODE_PIXELS);
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width=w;desc.Height=h;desc.MipLevels=1;desc.ArraySize=1;
        desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
        desc.Usage=D3D11_USAGE_DEFAULT;desc.BindFlags=D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE;
        captureStage=9; check_hresult(device->CreateTexture2D(&desc,nullptr,target.put()));
        desc.Usage=D3D11_USAGE_STAGING;desc.BindFlags=0;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        captureStage=10; check_hresult(device->CreateTexture2D(&desc,nullptr,staging.put()));
        captureStage=11; auto targetSurface=target.as<IDXGISurface>();
        auto props=D2D1::BitmapProperties1(static_cast<D2D1_BITMAP_OPTIONS>(D2D1_BITMAP_OPTIONS_TARGET|D2D1_BITMAP_OPTIONS_CANNOT_DRAW),
            D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_IGNORE),96,96);
        check_hresult(d2context->CreateBitmapFromDxgiSurface(targetSurface.get(),&props,targetBitmap.put()));
        d2context->SetTarget(targetBitmap.get());
        captureStage=12; auto interop=get_activation_factory<GraphicsCaptureItem>().as<IGraphicsCaptureItemInterop>();
        captureStage=13; check_hresult(interop->CreateForWindow(hwnd,guid_of<GraphicsCaptureItem>(),put_abi(item)));
        if(!item)throw hresult_error(E_POINTER);
        captureStage=14; sourceSize=item.Size();
        if(!SourceSize(sourceSize.Width,sourceSize.Height))throw hresult_error(E_INVALIDARG);
        try {
            captureStage=15; pool=Direct3D11CaptureFramePool::CreateFreeThreaded(runtime,DirectXPixelFormat::B8G8R8A8UIntNormalized,2,sourceSize);
            if(!pool)throw hresult_error(E_POINTER);
            captureStage=16; session=pool.CreateCaptureSession(item);
            if(!session)throw hresult_error(E_POINTER);
            // Only a user-authorized, supported Windows API may suppress the border.
            if(borderless)try{if(winrt::Windows::Foundation::Metadata::ApiInformation::IsPropertyPresent(L"Windows.Graphics.Capture.GraphicsCaptureSession",L"IsBorderRequired"))session.IsBorderRequired(false);}catch(...){}
            captureStage=17;
            if(!IsWindow(hwnd)||IsIconic(hwnd))throw hresult_error(E_ABORT);
            session.StartCapture();
            captureStage=0;
        } catch(...) {
            // A throwing constructor does not call ~Capture. Explicitly close
            // partially created WinRT resources before a fresh retry.
            CloseCapture();
            throw;
        }
    }
    void CloseCapture() noexcept {
        try{if(session)session.Close();}catch(...){}
        try{if(pool)pool.Close();}catch(...){}
        session=nullptr;pool=nullptr;
    }
    ~Capture(){
        CloseCapture();
        if(d2context)d2context->SetTarget(nullptr);
    }
    void PrepareSource(int sw,int sh) {
        if(source)return;
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width=sw;desc.Height=sh;desc.MipLevels=1;desc.ArraySize=1;
        desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
        desc.Usage=D3D11_USAGE_DEFAULT;desc.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;
        check_hresult(device->CreateTexture2D(&desc,nullptr,source.put()));
        auto surface=source.as<IDXGISurface>();
        auto props=D2D1::BitmapProperties1(D2D1_BITMAP_OPTIONS_NONE,
            D2D1::PixelFormat(desc.Format,D2D1_ALPHA_MODE_IGNORE),96,96);
        check_hresult(d2context->CreateBitmapFromDxgiSurface(surface.get(),&props,sourceBitmap.put()));
    }
    int Read(unsigned char* bytes,int length,int* age) {
        if(!bytes||!age||length!=w*h*4||!IsWindow(hwnd))return -1;
        Direct3D11CaptureFrame frame{nullptr};
        // Take the newest available frame, never a long backlog.
        for(int n=0;n<3;n++){auto next=pool.TryGetNextFrame();if(!next)break;if(frame)frame.Close();frame=std::move(next);}
        if(!frame)return 0;
        auto size=frame.ContentSize();
        if(!SourceSize(size.Width,size.Height))return -1;
        if(size.Width!=sourceSize.Width||size.Height!=sourceSize.Height){
            frame.Close();sourceBitmap=nullptr;source=nullptr;sourceSize=size;
            pool.Recreate(runtime,DirectXPixelFormat::B8G8R8A8UIntNormalized,2,size);return 0;
        }
        auto timestamp=frame.SystemRelativeTime();
        if(Age(timestamp)>180)return 0;
        auto access=frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
        com_ptr<ID3D11Texture2D> texture;
        check_hresult(access->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));
        D3D11_TEXTURE2D_DESC desc{};texture->GetDesc(&desc);
        if(desc.Format!=DXGI_FORMAT_B8G8R8A8_UNORM||desc.Width<static_cast<UINT>(size.Width)||desc.Height<static_cast<UINT>(size.Height))return -1;
        PrepareSource(size.Width,size.Height);
        D3D11_BOX box{0,0,0,static_cast<UINT>(size.Width),static_cast<UINT>(size.Height),1};
        context->CopySubresourceRegion(source.get(),0,0,0,0,texture.get(),0,&box);
        float scale=std::min(w/static_cast<float>(size.Width),h/static_cast<float>(size.Height));
        float dw=size.Width*scale,dh=size.Height*scale;
        auto dst=D2D1::RectF((w-dw)/2,(h-dh)/2,(w+dw)/2,(h+dh)/2);
        auto src=D2D1::RectF(0,0,static_cast<float>(size.Width),static_cast<float>(size.Height));
        d2context->BeginDraw();d2context->Clear(D2D1::ColorF(D2D1::ColorF::Black));
        d2context->DrawBitmap(sourceBitmap.get(),&dst,1.0f,D2D1_INTERPOLATION_MODE_LINEAR,&src,nullptr);
        check_hresult(d2context->EndDraw());
        context->CopyResource(staging.get(),target.get());
        D3D11_MAPPED_SUBRESOURCE mapped{};
        check_hresult(context->Map(staging.get(),0,D3D11_MAP_READ,0,&mapped));
        if(mapped.RowPitch<static_cast<UINT>(w*4)){context->Unmap(staging.get(),0);return -1;}
        for(int y=0;y<h;y++)std::memcpy(bytes+y*w*4,static_cast<unsigned char*>(mapped.pData)+static_cast<size_t>(y)*mapped.RowPitch,w*4);
        context->Unmap(staging.get(),0);
        *age=Age(timestamp);
        return *age<=180?1:0;
    }
};
}
extern "C" __declspec(dllexport) int __cdecl ss32_gpu_request_borderless() noexcept {
    try {
        Apartment apartment;
        if(!winrt::Windows::Foundation::Metadata::ApiInformation::IsPropertyPresent(L"Windows.Graphics.Capture.GraphicsCaptureSession",L"IsBorderRequired"))return 0;
        auto result=GraphicsCaptureAccess::RequestAccessAsync(GraphicsCaptureAccessKind::Borderless).get();
        return result==winrt::Windows::Security::Authorization::AppCapabilityAccess::AppCapabilityAccessStatus::Allowed?1:0;
    } catch(...) {return 0;}
}
extern "C" __declspec(dllexport) void* __cdecl ss32_gpu_open_borderless(HWND hwnd,int w,int h) noexcept {
    try{lastCaptureError=S_OK;return new Capture(hwnd,w,h,true);}catch(winrt::hresult_error const& e){lastCaptureError=e.code();return nullptr;}catch(...){lastCaptureError=E_FAIL;return nullptr;}
}
extern "C" __declspec(dllexport) int __cdecl ss32_gpu_probe() noexcept {
    try{Apartment apartment;if(!GraphicsCaptureSession::IsSupported())return 0;com_ptr<ID3D11Device> d;com_ptr<ID3D11DeviceContext> c;HardwareDevice(d,c);return 1;}catch(...){return 0;}
}
extern "C" __declspec(dllexport) void* __cdecl ss32_gpu_open(HWND hwnd,int w,int h) noexcept {
    try{lastCaptureError=S_OK;return new Capture(hwnd,w,h);}catch(winrt::hresult_error const& e){lastCaptureError=e.code();return nullptr;}catch(...){lastCaptureError=E_FAIL;return nullptr;}
}
extern "C" __declspec(dllexport) int __cdecl ss32_gpu_read(void* handle,unsigned char* bytes,int length,int* age) noexcept {
    try{lastCaptureError=S_OK;int result=handle?static_cast<Capture*>(handle)->Read(bytes,length,age):-1;if(result<0)lastCaptureError=E_FAIL;return result;}catch(winrt::hresult_error const& e){lastCaptureError=e.code();return -1;}catch(...){lastCaptureError=E_FAIL;return -1;}
}
extern "C" __declspec(dllexport) HRESULT __cdecl ss32_gpu_last_error() noexcept {return lastCaptureError;}
extern "C" __declspec(dllexport) int __cdecl ss32_gpu_last_stage() noexcept {return captureStage;}
extern "C" __declspec(dllexport) void __cdecl ss32_gpu_close(void* handle) noexcept {delete static_cast<Capture*>(handle);}
