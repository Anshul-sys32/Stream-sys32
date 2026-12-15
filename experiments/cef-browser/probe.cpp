// SYS32 experimental renderer. Original integration using the CEF public API.
#include <windows.h>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>
#include <algorithm>
#include "include/cef_app.h"
#include "include/cef_client.h"
#include "include/cef_command_line.h"
#include "include/cef_parser.h"
#include "include/cef_request_handler.h"
#include "include/cef_resource_request_handler.h"
#include "include/cef_permission_handler.h"
#include "include/cef_download_handler.h"
#include "include/cef_sandbox_win.h"
#include "include/cef_version_info.h"

namespace {
using Clock = std::chrono::steady_clock;
namespace fs = std::filesystem;
constexpr int Width=320, Height=180, Bytes=Width*Height*4;
const char* Fixture="data:text/html,%3Chtml%3E%3Cbody%20style%3D%22margin%3A0%3Bbackground%3Atransparent%22%3E%3Cdiv%20style%3D%22width%3A40px%3Bheight%3A40px%3Bbackground%3Ared%22%3E%3C%2Fdiv%3E%3C%2Fbody%3E%3C%2Fhtml%3E";

bool TrackerUrl(const CefString& url,bool widgetOnly) {
    CefURLParts p;
    if(!CefParseURL(url,p))return false;
    const auto scheme=CefString(&p.scheme).ToString();
    const auto host=CefString(&p.host).ToString();
    const auto port=CefString(&p.port).ToString();
    const auto path=CefString(&p.path).ToString();
    if(scheme!="https"||(!port.empty()&&port!="443")||
       !CefString(&p.username).empty()||!CefString(&p.password).empty())return false;
    if(host!="tracker.gg"&&!host.ends_with(".tracker.gg"))return false;
    if(!widgetOnly)return true;
    // Restrict the prototype's top-level page to an official streaming widget.
    if(host=="tracker.gg"||host=="www.tracker.gg")
        return path.starts_with("/overlays/overlay/")&&path.size()>18;
    return false;
}

class Probe final : public CefClient,public CefRenderHandler,public CefLifeSpanHandler,
                    public CefLoadHandler,public CefRequestHandler,public CefResourceRequestHandler,
                    public CefPermissionHandler,public CefDownloadHandler {
public:
    Probe(bool fixture,std::string url):fixture_(fixture),url_(std::move(url)){}
    CefRefPtr<CefRenderHandler> GetRenderHandler() override{return this;}
    CefRefPtr<CefLifeSpanHandler> GetLifeSpanHandler() override{return this;}
    CefRefPtr<CefLoadHandler> GetLoadHandler() override{return this;}
    CefRefPtr<CefRequestHandler> GetRequestHandler() override{return this;}
    CefRefPtr<CefPermissionHandler> GetPermissionHandler() override{return this;}
    CefRefPtr<CefDownloadHandler> GetDownloadHandler() override{return this;}

    void GetViewRect(CefRefPtr<CefBrowser>,CefRect& rect) override{rect=CefRect(0,0,Width,Height);}
    bool GetScreenInfo(CefRefPtr<CefBrowser>,CefScreenInfo& info) override {
        info.device_scale_factor=1.0f;info.rect=CefRect(0,0,Width,Height);
        info.available_rect=info.rect;return true;
    }
    void OnPaint(CefRefPtr<CefBrowser>,PaintElementType type,const RectList&,const void* buffer,int w,int h) override{
        if(type!=PET_VIEW||!loaded||failed||w!=Width||h!=Height||!buffer)return;
        const auto* p=static_cast<const unsigned char*>(buffer);
        pixels.assign(p,p+Bytes);++frames;
    }
    void OnAfterCreated(CefRefPtr<CefBrowser> b) override{
        browser=b;b->GetHost()->SetAudioMuted(true);
    }
    void OnBeforeClose(CefRefPtr<CefBrowser>) override{browser=nullptr;closed=true;}
    bool OnBeforePopup(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,int,const CefString&,const CefString&,
        cef_window_open_disposition_t,bool,const CefPopupFeatures&,CefWindowInfo&,CefRefPtr<CefClient>&,
        CefBrowserSettings&,CefRefPtr<CefDictionaryValue>&,bool*) override{return true;}
    void OnLoadStart(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame> frame,TransitionType) override{
        if(frame->IsMain()){loaded=false;pixels.clear();}
    }
    void OnLoadEnd(CefRefPtr<CefBrowser> b,CefRefPtr<CefFrame> frame,int status) override{
        if(!frame->IsMain())return;
        http=status;
        if((fixture_&&(status==0||status==200))||(!fixture_&&status>=200&&status<300)){
            loaded=true;loadedAt=Clock::now();b->GetHost()->Invalidate(PET_VIEW);
        }else{failed=true;pixels.clear();}
    }
    void OnLoadError(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame> frame,ErrorCode code,
        const CefString&,const CefString&) override{
        if(frame->IsMain()){loadError=static_cast<int>(code);failed=true;pixels.clear();}
    }
    bool OnBeforeBrowse(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame> frame,CefRefPtr<CefRequest> req,bool,bool) override{
        return !Allowed(req->GetURL(),frame->IsMain());
    }
    bool OnOpenURLFromTab(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,const CefString&,cef_window_open_disposition_t,bool) override{return true;}
    CefRefPtr<CefResourceRequestHandler> GetResourceRequestHandler(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,
        CefRefPtr<CefRequest>,bool,bool,const CefString&,bool&) override{return this;}
    ReturnValue OnBeforeResourceLoad(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,CefRefPtr<CefRequest> req,CefRefPtr<CefCallback>) override{
        const auto method=req->GetMethod().ToString();
        if(method!="GET"&&method!="HEAD")return RV_CANCEL;
        return Allowed(req->GetURL(),false)?RV_CONTINUE:RV_CANCEL;
    }
    bool OnRequestMediaAccessPermission(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,const CefString&,uint32_t,
        CefRefPtr<CefMediaAccessCallback> callback) override{callback->Cancel();return true;}
    bool OnShowPermissionPrompt(CefRefPtr<CefBrowser>,uint64_t,const CefString&,uint32_t,
        CefRefPtr<CefPermissionPromptCallback> callback) override{callback->Continue(CEF_PERMISSION_RESULT_DENY);return true;}
    bool CanDownload(CefRefPtr<CefBrowser>,const CefString&,const CefString&) override{return false;}
    bool OnBeforeDownload(CefRefPtr<CefBrowser>,CefRefPtr<CefDownloadItem>,const CefString&,
        CefRefPtr<CefBeforeDownloadCallback>) override{return true;}

    bool Allowed(const CefString& url,bool main) const{
        // The fixture uses only the built-in data document. The optional network
        // experiment uses the exact official widget URL, HTTPS Tracker.gg resources,
        // and no unrelated host. Do not defeat verification or load private profiles.
        const auto value=url.ToString();
        if(fixture_)return value==url_||value=="about:blank";
        if(main)return value==url_&&TrackerUrl(url,true);
        return TrackerUrl(url,false)||value.starts_with("data:");
    }
    void Start(){
        CefWindowInfo window;window.SetAsWindowless(nullptr);
        window.shared_texture_enabled=false;
        CefBrowserSettings settings;settings.windowless_frame_rate=5;settings.background_color=0;
        if(!CefBrowserHost::CreateBrowserSync(window,this,url_,settings,nullptr,nullptr))failed=true;
    }
    bool FixturePixels() const{
        if(pixels.size()!=Bytes)return false;
        const size_t red=(10*Width+10)*4,clear=(100*Width+100)*4;
        return pixels[red]<10&&pixels[red+1]<10&&pixels[red+2]>245&&pixels[red+3]>245&&pixels[clear+3]==0;
    }
    CefRefPtr<CefBrowser> browser;
    std::vector<unsigned char> pixels;
    bool loaded=false,failed=false,closed=false;
    int http=0,loadError=0,frames=0;
    Clock::time_point loadedAt{};
private:
    const bool fixture_;
    const std::string url_;
    IMPLEMENT_REFCOUNTING(Probe);
};

class App final:public CefApp,public CefBrowserProcessHandler{
public:
    explicit App(CefRefPtr<Probe> p):probe_(p){}
    CefRefPtr<CefBrowserProcessHandler> GetBrowserProcessHandler() override{return this;}
    void OnContextInitialized() override{probe_->Start();}
private:
    CefRefPtr<Probe> probe_;
    IMPLEMENT_REFCOUNTING(App);
};

bool SaveFrame(const fs::path& dir,const std::vector<unsigned char>& pixels){
    if(pixels.size()!=Bytes)return false;
    std::ofstream raw(dir/L"frame.bgra",std::ios::binary);
    raw.write(reinterpret_cast<const char*>(pixels.data()),Bytes);
    BITMAPFILEHEADER file{};BITMAPINFOHEADER info{};
    file.bfType=0x4d42;file.bfOffBits=sizeof(file)+sizeof(info);file.bfSize=file.bfOffBits+Bytes;
    info.biSize=sizeof(info);info.biWidth=Width;info.biHeight=-Height;info.biPlanes=1;info.biBitCount=32;
    info.biCompression=BI_RGB;info.biSizeImage=Bytes;
    std::ofstream bmp(dir/L"preview.bmp",std::ios::binary);
    bmp.write(reinterpret_cast<const char*>(&file),sizeof(file));
    bmp.write(reinterpret_cast<const char*>(&info),sizeof(info));
    bmp.write(reinterpret_cast<const char*>(pixels.data()),Bytes);
    return raw.good()&&bmp.good();
}
} // namespace

// Current Windows CEF uses its sandboxed bootstrap executable to load this DLL.
// There is deliberately no unsandboxed executable or no-sandbox fallback.
CEF_BOOTSTRAP_EXPORT int RunWinMain(HINSTANCE instance,LPWSTR,int,void* sandbox_info,cef_version_info_t*){
    CefMainArgs args(instance);
    // CEF handles the sandbox type of each subprocess. Its bootstrap can
    // supply null sandbox_info for framework-designated subprocess types.
    const int child=CefExecuteProcess(args,nullptr,sandbox_info);
    if(child>=0)return child;
    if(!sandbox_info)return 10; // Browser process must have sandbox services.
    auto cmd=CefCommandLine::CreateCommandLine();cmd->InitFromString(GetCommandLineW());
    const bool fixture=!cmd->HasSwitch("tracker-probe");
    // CEF's Windows bootstrap deliberately changes CWD to the EXE directory.
    // The launcher supplies an explicit, unique absolute workspace instead.
    wchar_t work[32768]{};
    const DWORD length=GetEnvironmentVariableW(L"SYS32_CEF_PROBE_WORKSPACE",work,static_cast<DWORD>(std::size(work)));
    if(length==0||length>=std::size(work))return 11;
    const fs::path dir(work);
    std::error_code ec;
    if(!dir.is_absolute()||!fs::is_directory(dir,ec)||ec)return 11;
    if(fs::exists(dir/L"status.txt",ec)||ec||fs::exists(dir/L"frame.bgra",ec)||ec)return 11;
    {std::ofstream marker(dir/L"started.txt");marker<<"bootstrap=entered\n";if(!marker.good())return 11;}
    std::string url=Fixture;
    if(!fixture){
        // The launcher supplies the URL in a short-lived file, never an argument.
        std::ifstream input(dir/L"url.txt",std::ios::binary);
        if(!input)return 12;
        char data[2049]{};
        input.read(data,sizeof(data));
        if(input.gcount()<=0||input.gcount()>2048)return 12;
        url.assign(data,static_cast<size_t>(input.gcount()));
        while(!url.empty()&&(url.back()=='\r'||url.back()=='\n'))url.pop_back();
        if(std::any_of(url.begin(),url.end(),[](unsigned char c){return c<=32||c==127;}))return 12;
        if(!TrackerUrl(url,true))return 12;
    }
    CefSettings settings;settings.no_sandbox=false;settings.windowless_rendering_enabled=true;
    settings.command_line_args_disabled=true;settings.log_severity=LOGSEVERITY_DISABLE;
    CefString(&settings.root_cache_path)=(dir/L"profile").wstring();
    CefString(&settings.log_file)=(dir/L"cef.log").wstring();
    CefRefPtr<Probe> probe=new Probe(fixture,url);
    CefRefPtr<App> app=new App(probe);
    if(!CefInitialize(args,settings,app.get(),sandbox_info)){
        std::ofstream status(dir/L"status.txt");status<<"result=initialization-failed\ncef_exit="<<CefGetExitCode()<<"\n";return 13;
    }
    auto deadline=Clock::now()+std::chrono::seconds(25);
    bool ok=false;
    while(Clock::now()<deadline&&!probe->failed&&!probe->closed){
        CefDoMessageLoopWork();
        if(fixture?probe->FixturePixels():(probe->loaded&&!probe->pixels.empty()&&Clock::now()-probe->loadedAt>=std::chrono::seconds(3))){
            ok=true;break;
        }
        Sleep(10);
    }
    // Snapshot the callback-owned data before closing. No CEF buffer outlives OnPaint.
    auto pixels=probe->pixels;
    const int http=probe->http,loadError=probe->loadError,frames=probe->frames;
    if(probe->browser)probe->browser->GetHost()->CloseBrowser(true);
    else probe->closed=true;
    deadline=Clock::now()+std::chrono::seconds(8);
    while(!probe->closed&&Clock::now()<deadline){CefDoMessageLoopWork();Sleep(10);}
    if(!probe->closed){
        std::ofstream status(dir/L"status.txt");status<<"result=close-timeout\n";
        return 14; // Do not call CefShutdown while a browser is alive.
    }
    probe=nullptr;app=nullptr;
    CefShutdown();
    const bool saved=ok&&SaveFrame(dir,pixels);
    std::ofstream status(dir/L"status.txt");
    status<<"sandbox=required\nmode="<<(fixture?"fixture":"tracker")<<"\nhttp="<<http<<"\nload_error="<<loadError
          <<"\nframes="<<frames<<"\nwidth="<<Width<<"\nheight="<<Height<<"\nresult="<<(saved?"rendered":ok?"write-failed":"unavailable")<<"\n";
    status.close();
    if(!ok)return (http==401||http==403||http==429)?15:16;
    return saved&&status.good()?0:17;
}
