// SYS32 experimental renderer. Original integration using the CEF public API.
#include <windows.h>
#include "provider_policy.h"
#include "provider_cooldown.h"
#include <chrono>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>
#include <algorithm>
#include <atomic>
#include <mutex>
#include <map>
#include <memory>
#include "include/cef_string_visitor.h"
#include "include/cef_display_handler.h"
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
int Width=320, Height=180, Bytes=Width*Height*4, RefreshFps=5;
const char* Fixture="data:text/html,%3Chtml%3E%3Cbody%20style%3D%22margin%3A0%3Bbackground%3Atransparent%22%3E%3Cdiv%20style%3D%22width%3A40px%3Bheight%3A40px%3Bbackground%3Ared%22%3E%3C%2Fdiv%3E%3C%2Fbody%3E%3C%2Fhtml%3E";

bool ProviderUrl(const sys32::browser::ProviderPolicy& policy,const CefString& url,bool widgetOnly) {
    CefURLParts p;
    if(!CefParseURL(url,p))return false;
    const auto scheme=CefString(&p.scheme).ToString();
    const auto host=CefString(&p.host).ToString();
    const auto port=CefString(&p.port).ToString();
    const auto path=CefString(&p.path).ToString();
    const bool credentials=!CefString(&p.username).empty()||!CefString(&p.password).empty();
    return widgetOnly?sys32::browser::NavigationAllowed(policy,scheme,host,port,credentials,path):
        sys32::browser::ResourceAllowed(policy,scheme,host,port,credentials);
}

struct ParsedOrigin{
    std::string scheme,host,port;
    bool credentials=false;
    sys32::browser::WebOrigin View()const{return {scheme,host,port,credentials};}
};
bool ParseOrigin(const CefString& url,ParsedOrigin& result){
    CefURLParts p;
    if(!CefParseURL(url,p))return false;
    result={CefString(&p.scheme).ToString(),CefString(&p.host).ToString(),CefString(&p.port).ToString(),
        !CefString(&p.username).empty()||!CefString(&p.password).empty()};
    return sys32::browser::ValidWebOrigin(result.View());
}
struct PixelStats {
    int visible=0,transparent=0,nonblack=0,variation=0;
};
PixelStats Analyze(const std::vector<unsigned char>& pixels){
    PixelStats stats;
    if(pixels.size()!=static_cast<size_t>(Bytes))return stats;
    // Analyze the actual composition over a neutral gray background, not the
    // raw RGB channels of transparent pixels. Uniform opaque pages also fail.
    const auto composite=[](unsigned char channel,unsigned char alpha){
        return std::min(255,static_cast<int>(channel)+(255-alpha)*96/255);
    };
    int lo=255,hi=0;
    for(size_t i=0;i<pixels.size();i+=4){
        const auto a=pixels[i+3];
        if(a>0)++stats.visible;else ++stats.transparent;
        if(a>0&&(pixels[i]>8||pixels[i+1]>8||pixels[i+2]>8))++stats.nonblack;
        for(int c=0;c<3;++c){
            int v=composite(pixels[i+c],a);
            lo=std::min(lo,v);hi=std::max(hi,v);
        }
    }
    stats.variation=hi-lo;
    return stats;
}
struct TextState{
    std::atomic<unsigned> generation{0};
    std::atomic<int> consecutive{0};
    std::atomic<long long> lastMs{0};
};
long long TextClockMs(){
    return std::chrono::duration_cast<std::chrono::milliseconds>(Clock::now().time_since_epoch()).count();
}
class WidgetTextVisitor final:public CefStringVisitor{
public:
    WidgetTextVisitor(std::shared_ptr<TextState> state,unsigned generation):state_(std::move(state)),generation_(generation){}
    void Visit(const CefString& value) override{
        if(state_->generation.load()!=generation_)return;
        const bool ready=sys32::browser::WidgetTextReady(value.ToString());
        if(ready){if(state_->consecutive.load()<2)state_->consecutive.fetch_add(1);}
        else state_->consecutive.store(0);
        state_->lastMs.store(TextClockMs());
    }
private:
    std::shared_ptr<TextState> state_;
    unsigned generation_;
    IMPLEMENT_REFCOUNTING(WidgetTextVisitor);
};
class Probe final : public CefClient,public CefRenderHandler,public CefLifeSpanHandler,
                    public CefLoadHandler,public CefRequestHandler,public CefResourceRequestHandler,
                    public CefPermissionHandler,public CefDownloadHandler,public CefDisplayHandler {
public:
    Probe(bool fixture,std::string url,const sys32::browser::ProviderPolicy& policy,bool compatibility,std::shared_ptr<sys32::browser::ProviderCooldown> cooldown):
        fixture_(fixture),url_(std::move(url)),policy_(policy),compatibility_(compatibility),
        tracker_(!fixture&&ProviderUrl(policy_,url_,true)),cooldown_(std::move(cooldown)){ParseOrigin(url_,origin_);}
    CefRefPtr<CefRenderHandler> GetRenderHandler() override{return this;}
    CefRefPtr<CefLifeSpanHandler> GetLifeSpanHandler() override{return this;}
    CefRefPtr<CefLoadHandler> GetLoadHandler() override{return this;}
    CefRefPtr<CefRequestHandler> GetRequestHandler() override{return this;}
    CefRefPtr<CefPermissionHandler> GetPermissionHandler() override{return this;}
    CefRefPtr<CefDownloadHandler> GetDownloadHandler() override{return this;}
    CefRefPtr<CefDisplayHandler> GetDisplayHandler() override{return this;}
    bool OnConsoleMessage(CefRefPtr<CefBrowser>,cef_log_severity_t level,const CefString&,const CefString&,int) override{
        if(level==LOGSEVERITY_ERROR||level==LOGSEVERITY_FATAL)++consoleErrors;
        return true; // Never record console messages, which can contain widget tokens.
    }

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
        if(frame->IsMain()){loaded=false;pixels.clear();textState->generation.fetch_add(1);textState->consecutive.store(0);textState->lastMs.store(0);}
    }
    void OnLoadEnd(CefRefPtr<CefBrowser> b,CefRefPtr<CefFrame> frame,int status) override{
        if(!frame->IsMain())return;
        http=status;
        if(status==429&&cooldown_&&Cooldown()==0)cooldown_->Record("");
        if((fixture_&&(status==0||status==200))||(!fixture_&&status>=200&&status<300)){
            loaded=true;loadedAt=Clock::now();b->GetHost()->Invalidate(PET_VIEW);
        }else{failed=true;pixels.clear();}
    }
    void OnLoadError(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame> frame,ErrorCode code,
        const CefString&,const CefString&) override{
        if(frame->IsMain()){loadError=static_cast<int>(code);failed=true;pixels.clear();}
    }
    void CheckText(){
        if(!tracker_||!loaded||!browser||Clock::now()<nextText)return;
        nextText=Clock::now()+std::chrono::seconds(1);
        auto frame=browser->GetMainFrame();
        if(frame)frame->GetText(new WidgetTextVisitor(textState,textState->generation.load()));
    }
    bool TextReady()const{
        return !tracker_||(textState->consecutive.load()>=2&&textState->lastMs.load()>0&&TextClockMs()-textState->lastMs.load()<5000);
    }
    int64_t Cooldown()const{return cooldown_?cooldown_->Active():0;}
    bool OnBeforeBrowse(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame> frame,CefRefPtr<CefRequest> req,bool,bool) override{
        return Cooldown()!=0||!Allowed(req->GetURL(),frame->IsMain())||(frame->IsMain()&&!sys32::browser::MethodAllowed(req->GetMethod().ToString()));
    }
    bool OnCertificateError(CefRefPtr<CefBrowser>,cef_errorcode_t,const CefString&,CefRefPtr<CefSSLInfo>,CefRefPtr<CefCallback>) override{return false;}
    bool OnOpenURLFromTab(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,const CefString&,cef_window_open_disposition_t,bool) override{return true;}
    CefRefPtr<CefResourceRequestHandler> GetResourceRequestHandler(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,
        CefRefPtr<CefRequest>,bool,bool,const CefString&,bool&) override{return this;}
    ReturnValue OnBeforeResourceLoad(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,CefRefPtr<CefRequest> req,CefRefPtr<CefCallback>) override{
        if(Cooldown()!=0)return RV_CANCEL;
        const auto method=req->GetMethod().ToString();
        CefURLParts methodParts;
        const std::string methodHost=CefParseURL(req->GetURL(),methodParts)?CefString(&methodParts.host).ToString():"";
        const bool navigation=req->GetResourceType()==RT_MAIN_FRAME;
        const bool methodOk=fixture_?sys32::browser::MethodAllowed(method):
            compatibility_?sys32::browser::CompatibilityMethod(method,navigation):
            tracker_?sys32::browser::ApiMethodAllowed(method,methodHost,!navigation&&req->GetResourceType()==RT_XHR):
            sys32::browser::MethodAllowed(method);
        if(!methodOk){
            ++blockedMethods;
            std::lock_guard<std::mutex> lock(resourceMutex);
            // Only fixed method labels and reviewed domain names, never request bodies or paths.
            const auto key=(method=="POST"?"POST":method=="OPTIONS"?"OPTIONS":"OTHER")+std::string(" ")+SafeHost(methodHost);
            if(blockedMethodHosts.size()<32||blockedMethodHosts.contains(key))++blockedMethodHosts[key];
            return RV_CANCEL;
        }
        if(Allowed(req->GetURL(),navigation)){
            CefURLParts parts;
            if(CefParseURL(req->GetURL(),parts)){
                auto host=CefString(&parts.host).ToString();
                if(!host.empty()){
                    std::lock_guard<std::mutex> lock(resourceMutex);
                    if(allowedHosts.size()<32||allowedHosts.contains(host))++allowedHosts[host];
                }
            }
            return RV_CONTINUE;
        }
        ++blockedResources;
        // Only public DNS-style host names, never URLs, paths, query strings or console text.
        CefURLParts parts;
        if(CefParseURL(req->GetURL(),parts)){
            auto host=CefString(&parts.host).ToString();
            if(!host.empty()&&host.size()<=253&&std::all_of(host.begin(),host.end(),[](unsigned char c){return (c>='a'&&c<='z')||(c>='0'&&c<='9')||c=='.'||c=='-';})){
                std::lock_guard<std::mutex> lock(resourceMutex);
                if(blockedHosts.size()<32||blockedHosts.contains(host))++blockedHosts[host];
            }
        }
        return RV_CANCEL;
    }
    void OnResourceRedirect(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,CefRefPtr<CefRequest> req,
        CefRefPtr<CefResponse>,CefString& newUrl) override{
        if(!Allowed(newUrl,req->GetResourceType()==RT_MAIN_FRAME)){
            ++blockedResources;
            newUrl="about:blank"; // Never follow a blocked target onto the network.
        }
    }
    static std::string SafeHost(const std::string& host){
        return !host.empty()&&host.size()<=253&&std::all_of(host.begin(),host.end(),[](unsigned char c){return (c>='a'&&c<='z')||(c>='0'&&c<='9')||c=='.'||c=='-';})?host:"other";
    }
    void Observe429(CefRefPtr<CefRequest> req,CefRefPtr<CefResponse> response){
        if(!cooldown_||!req||!response||response->GetStatus()!=429)return;
        ParsedOrigin target;if(!ParseOrigin(req->GetURL(),target))return;
        const bool sameProvider=sys32::browser::TrackerHost(origin_.host)?
            sys32::browser::TrackerHost(target.host):sys32::browser::SameOrigin(target.View(),origin_.View());
        if(sameProvider)cooldown_->Record(response->GetHeaderByName("Retry-After").ToString());
    }
    bool OnResourceResponse(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,CefRefPtr<CefRequest> req,
        CefRefPtr<CefResponse> response) override{
        Observe429(req,response);return false;
    }
    void OnResourceLoadComplete(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,CefRefPtr<CefRequest> req,
        CefRefPtr<CefResponse> response,URLRequestStatus status,int64_t) override{
        if(status!=UR_SUCCESS)++resourceFailures;
        if(response&&response->GetStatus()==429&&Cooldown()==0)Observe429(req,response);
        if(response&&response->GetStatus()>=400){
            ++resourceHttpErrors;
            CefURLParts parts;
            const auto host=req&&CefParseURL(req->GetURL(),parts)?SafeHost(CefString(&parts.host).ToString()):"other";
            const auto key=host+" status="+std::to_string(response->GetStatus());
            std::lock_guard<std::mutex> lock(resourceMutex);
            if(httpErrorHosts.size()<32||httpErrorHosts.contains(key))++httpErrorHosts[key];
        }
    }
    std::string Diagnostics(){
        std::lock_guard<std::mutex> lock(resourceMutex);
        std::string result;
        for(const auto& [host,count]:allowedHosts)result+="allowed_host="+host+" count="+std::to_string(count)+"\n";
        for(const auto& [host,count]:blockedHosts)result+="blocked_host="+host+" count="+std::to_string(count)+"\n";
        for(const auto& [key,count]:blockedMethodHosts)result+="blocked_method="+key+" count="+std::to_string(count)+"\n";
        for(const auto& [key,count]:httpErrorHosts)result+="http_error_host="+key+" count="+std::to_string(count)+"\n";
        result+="text_ready="+std::to_string(TextReady()?1:0)+"\n";
        result+="resource_failures="+std::to_string(resourceFailures.load())+"\nresource_http_errors="+std::to_string(resourceHttpErrors.load())+"\nconsole_errors="+std::to_string(consoleErrors.load())+"\n";
        return result;
    }
    bool OnRequestMediaAccessPermission(CefRefPtr<CefBrowser>,CefRefPtr<CefFrame>,const CefString&,uint32_t,
        CefRefPtr<CefMediaAccessCallback> callback) override{callback->Cancel();return true;}
    bool OnShowPermissionPrompt(CefRefPtr<CefBrowser>,uint64_t,const CefString&,uint32_t,
        CefRefPtr<CefPermissionPromptCallback> callback) override{callback->Continue(CEF_PERMISSION_RESULT_DENY);return true;}
    bool CanDownload(CefRefPtr<CefBrowser>,const CefString&,const CefString&) override{return false;}
    bool OnBeforeDownload(CefRefPtr<CefBrowser>,CefRefPtr<CefDownloadItem>,const CefString&,
        CefRefPtr<CefBeforeDownloadCallback>) override{return true;}

    bool Allowed(const CefString& url,bool main) const{
        const auto value=url.ToString();
        if(fixture_)return value==url_||value=="about:blank";
        if(!main&&(value=="about:blank"||value.starts_with("data:")))return true;
        ParsedOrigin target;
        if(!main&&value.starts_with("blob:")){
            if(!ParseOrigin(value.substr(5),target))return false;
            return sys32::browser::SameOrigin(target.View(),origin_.View());
        }
        if(!ParseOrigin(url,target))return false;
        if(main){
            if(!sys32::browser::SameOrigin(target.View(),origin_.View()))return false;
            // Official Tracker widgets cannot navigate into login/editor pages.
            return !tracker_||value==url_;
        }
        if(compatibility_)return sys32::browser::CompatibilityResource(target.View(),origin_.View());
        if(tracker_)return ProviderUrl(policy_,url,false);
        return sys32::browser::SameOrigin(target.View(),origin_.View());
    }
    bool Ready()const{
        if(!loaded||failed||pixels.size()!=static_cast<size_t>(Bytes))return false;
        if(fixture_)return FixturePixels();
        if(!tracker_)return true; // Valid transparent or canvas-only overlays are supported.
        const auto stats=Analyze(pixels);
        return TextReady()&&Clock::now()-loadedAt>=std::chrono::seconds(3)&&
            sys32::browser::VisibleContent(stats.visible,stats.nonblack,stats.variation);
    }
    void Start(){
        CefWindowInfo window;window.SetAsWindowless(nullptr);
        window.shared_texture_enabled=false;
        CefBrowserSettings settings;settings.windowless_frame_rate=RefreshFps;settings.background_color=0;
        if(!CefBrowserHost::CreateBrowserSync(window,this,url_,settings,nullptr,nullptr))failed=true;
    }
    bool FixturePixels() const{
        if(pixels.size()!=static_cast<size_t>(Bytes))return false;
        const size_t red=(10*Width+10)*4,clear=(100*Width+100)*4;
        return pixels[red]<10&&pixels[red+1]<10&&pixels[red+2]>245&&pixels[red+3]>245&&pixels[clear+3]==0;
    }
    CefRefPtr<CefBrowser> browser;
    std::vector<unsigned char> pixels;
    bool loaded=false,failed=false,closed=false;
    int http=0,loadError=0,frames=0;
    std::atomic<int> blockedResources{0},blockedMethods{0},resourceFailures{0},resourceHttpErrors{0},consoleErrors{0};
    std::mutex resourceMutex;
    std::map<std::string,int> blockedHosts,allowedHosts,blockedMethodHosts,httpErrorHosts;
    std::shared_ptr<TextState> textState=std::make_shared<TextState>();
    Clock::time_point nextText{};
    Clock::time_point loadedAt{};
private:
    const bool fixture_;
    const std::string url_;
    const sys32::browser::ProviderPolicy policy_;
    const bool compatibility_,tracker_;
    const std::shared_ptr<sys32::browser::ProviderCooldown> cooldown_;
    ParsedOrigin origin_;
    IMPLEMENT_REFCOUNTING(Probe);
};

class App final:public CefApp,public CefBrowserProcessHandler{
public:
    explicit App(CefRefPtr<Probe> p):probe_(p){}
    CefRefPtr<CefBrowserProcessHandler> GetBrowserProcessHandler() override{return this;}
    void OnContextInitialized() override{probe_->Start();}
    void OnBeforeCommandLineProcessing(const CefString&,CefRefPtr<CefCommandLine> command) override{
        // Normal Chromium security remains enabled. Bound the HTTP disk cache;
        // site storage is separate and can be cleared from desktop settings.
        command->AppendSwitchWithValue("disk-cache-size","67108864");
        command->AppendSwitch("disable-extensions");
    }
private:
    CefRefPtr<Probe> probe_;
    IMPLEMENT_REFCOUNTING(App);
};

bool AtomicWrite(const fs::path& target,const char* bytes,size_t count){
    auto temp=target;temp+=L".tmp";
    std::ofstream out(temp,std::ios::binary|std::ios::trunc);
    out.write(bytes,static_cast<std::streamsize>(count));out.close();
    if(!out.good())return false;
    return MoveFileExW(temp.c_str(),target.c_str(),MOVEFILE_REPLACE_EXISTING)!=FALSE;
}
bool WriteState(const fs::path& dir,const std::string& state){
    return AtomicWrite(dir/L"live-state.txt",state.data(),state.size());
}
int ReadIntEnv(const wchar_t* key,int fallback,int low,int high){
    wchar_t value[32]{};
    auto n=GetEnvironmentVariableW(key,value,static_cast<DWORD>(std::size(value)));
    if(!n)return fallback;
    if(n>=std::size(value))return -1;
    wchar_t* end=nullptr;
    long parsed=wcstol(value,&end,10);
    return end&&!*end&&parsed>=low&&parsed<=high?static_cast<int>(parsed):-1;
}
bool SaveFrame(const fs::path& dir,const std::vector<unsigned char>& pixels){
    if(pixels.size()!=static_cast<size_t>(Bytes))return false;
    std::ofstream raw(dir/L"frame.bgra",std::ios::binary);
    raw.write(reinterpret_cast<const char*>(pixels.data()),Bytes);
    BITMAPFILEHEADER file{};BITMAPINFOHEADER info{};
    file.bfType=0x4d42;file.bfOffBits=sizeof(file)+sizeof(info);file.bfSize=file.bfOffBits+Bytes;
    info.biSize=sizeof(info);info.biWidth=Width;info.biHeight=-Height;info.biPlanes=1;info.biBitCount=32;
    info.biCompression=BI_RGB;info.biSizeImage=Bytes;
    std::ofstream bmp(dir/L"preview.bmp",std::ios::binary);
    bmp.write(reinterpret_cast<const char*>(&file),sizeof(file));
    bmp.write(reinterpret_cast<const char*>(&info),sizeof(info));
    // BMP viewers commonly treat transparent pixels as black. Composite a
    // separate diagnostic preview over gray; preserve the original BGRA file.
    auto preview=pixels;
    for(size_t i=0;i<preview.size();i+=4){
        const int background=(255-preview[i+3])*96/255;
        for(int c=0;c<3;++c)preview[i+c]=static_cast<unsigned char>(std::min(255,static_cast<int>(preview[i+c])+background));
        preview[i+3]=255;
    }
    bmp.write(reinterpret_cast<const char*>(preview.data()),Bytes);
    raw.close();bmp.close();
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
    const bool live=cmd->HasSwitch("live");
    const bool fixture=!cmd->HasSwitch("tracker-probe")&&!cmd->HasSwitch("overlay-probe");
    wchar_t mode[32]{};
    const auto modeLength=GetEnvironmentVariableW(L"SYS32_CEF_MODE",mode,static_cast<DWORD>(std::size(mode)));
    if(modeLength>=std::size(mode))return 11;
    const bool compatibility=std::wstring_view(mode)!=L"restricted";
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
    HANDLE parent=nullptr;
    if(live||!fixture){
        Width=ReadIntEnv(L"SYS32_CEF_WIDTH",320,64,1920);
        Height=ReadIntEnv(L"SYS32_CEF_HEIGHT",180,64,1920);
        RefreshFps=ReadIntEnv(L"SYS32_CEF_FPS",5,1,5);
        if(Width<64||Height<64||Width*Height>1920*1080||RefreshFps<1)return 11;
        Bytes=Width*Height*4;
        if(live){
            const int pid=ReadIntEnv(L"SYS32_CEF_PARENT",0,1,2147483647);
            if(pid<=0)return 11;
            parent=OpenProcess(SYNCHRONIZE,FALSE,static_cast<DWORD>(pid));
            if(!parent)return 11;
        }
    }
    std::string url=Fixture;
    std::shared_ptr<sys32::browser::ProviderCooldown> cooldown;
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
        ParsedOrigin source;
        if(!ParseOrigin(url,source)||(cmd->HasSwitch("tracker-probe")&&!ProviderUrl(sys32::browser::Tracker,url,true)))return 12;
        wchar_t cooldownEnv[32768]{};
        const auto n=GetEnvironmentVariableW(L"SYS32_CEF_COOLDOWNS",cooldownEnv,static_cast<DWORD>(std::size(cooldownEnv)));
        if(!n||n>=std::size(cooldownEnv))return 11;
        const fs::path root(cooldownEnv);if(!root.is_absolute())return 11;
        fs::create_directories(root,ec);if(ec||!fs::is_directory(root,ec)||ec)return 11;
        cooldown=std::make_shared<sys32::browser::ProviderCooldown>(root,sys32::browser::CooldownKey(source.View()));
        const auto until=cooldown->Active();
        if(until!=0){
            const auto state=sys32::browser::CooldownState(until);WriteState(dir,state);
            std::ofstream status(dir/L"status.txt");status<<"result="<<state<<"\n";return 18;
        }
    }
    CefSettings settings;settings.no_sandbox=false;settings.windowless_rendering_enabled=true;
    settings.command_line_args_disabled=true;settings.log_severity=LOGSEVERITY_DISABLE;
    // Equal cache/root paths create an isolated disk-backed browser context.
    // The host supplies a separate directory per overlay and policy.
    wchar_t profileEnv[32768]{};
    const auto profileLength=GetEnvironmentVariableW(L"SYS32_CEF_PROFILE",profileEnv,static_cast<DWORD>(std::size(profileEnv)));
    if(profileLength>=std::size(profileEnv))return 11;
    const fs::path profile=profileLength?fs::path(profileEnv):dir/L"profile";
    if(!profile.is_absolute())return 11;
    fs::create_directories(profile,ec);
    if(ec||!fs::is_directory(profile,ec)||ec)return 11;
    CefString(&settings.root_cache_path)=profile.wstring();
    CefString(&settings.cache_path)=profile.wstring();
    CefString(&settings.log_file)=(dir/L"cef.log").wstring();
    CefRefPtr<Probe> probe=new Probe(fixture,url,sys32::browser::Tracker,compatibility,cooldown);
    CefRefPtr<App> app=new App(probe);
    if(!CefInitialize(args,settings,app.get(),sandbox_info)){
        std::ofstream status(dir/L"status.txt");status<<"result=initialization-failed\ncef_exit="<<CefGetExitCode()<<"\n";return 13;
    }
    if(live){
        const auto startupDeadline=Clock::now()+std::chrono::seconds(45);
        auto nextFrame=Clock::now(),nextHeartbeat=Clock::now(),nextCooldown=Clock::now();
        std::vector<unsigned char> previous;
        bool everReady=false;
        std::string state="loading";
        while(WaitForSingleObject(parent,0)==WAIT_TIMEOUT&&!fs::exists(dir/L"stop")&&!probe->closed){
            CefDoMessageLoopWork();
            const auto now=Clock::now();
            if(now>=nextCooldown||probe->failed){
                const auto until=probe->Cooldown();if(until!=0){state=sys32::browser::CooldownState(until);break;}
                nextCooldown=now+std::chrono::milliseconds(200);
            }
            if(probe->failed){state="http="+std::to_string(probe->http)+";load_error="+std::to_string(probe->loadError);break;}
            probe->CheckText();
            if(!everReady&&now>=startupDeadline){state="no-visible-content";break;}
            if(now>=nextFrame){
                nextFrame=now+std::chrono::milliseconds(1000/RefreshFps);
                if(probe->loaded&&probe->browser)probe->browser->GetHost()->Invalidate(PET_VIEW);
                const bool ready=probe->Ready();
                if(ready&&probe->pixels.size()==static_cast<size_t>(Bytes)){
                    if(previous!=probe->pixels&&AtomicWrite(dir/L"live-frame.bgra",reinterpret_cast<const char*>(probe->pixels.data()),probe->pixels.size()))previous=probe->pixels;
                    if(!previous.empty()){everReady=true;state="ready";}else state="loading";
                }else{
                    state="loading";
                    std::error_code ignore;fs::remove(dir/L"live-frame.bgra",ignore);previous.clear();
                }
            }
            if(now>=nextHeartbeat){
                WriteState(dir,state); // A transient file-sharing collision is not a renderer crash.
                const auto diagnostic=probe->Diagnostics();
                AtomicWrite(dir/L"live-diagnostics.txt",diagnostic.data(),diagnostic.size());
                nextHeartbeat=now+std::chrono::seconds(1);
            }
            Sleep(10);
        }
        if(state.starts_with("rate-limited;")||state=="cooldown-storage-error"){
            WriteState(dir,state);std::error_code ignore;fs::remove(dir/L"live-frame.bgra",ignore);
        }
        CloseHandle(parent);
        if(probe->browser)probe->browser->GetHost()->CloseBrowser(true);else probe->closed=true;
        auto closeDeadline=Clock::now()+std::chrono::seconds(8);
        while(!probe->closed&&Clock::now()<closeDeadline){CefDoMessageLoopWork();Sleep(10);}
        if(!probe->closed)return 14;
        const auto diagnostic=probe->Diagnostics();
        AtomicWrite(dir/L"live-diagnostics.txt",diagnostic.data(),diagnostic.size());
        const auto until=probe->Cooldown();if(until!=0)state=sys32::browser::CooldownState(until);
        probe=nullptr;app=nullptr;CefShutdown();
        WriteState(dir,state=="ready"||state=="loading"?"stopped":state);
        return 0;
    }
    auto deadline=Clock::now()+std::chrono::seconds(45);
    bool ok=false;
    int64_t rateLimit=0;
    auto nextPaint=Clock::now();
    while(Clock::now()<deadline&&!probe->failed&&!probe->closed){
        CefDoMessageLoopWork();
        rateLimit=probe->Cooldown();if(rateLimit!=0)break;
        probe->CheckText();
        if(probe->Ready()){
            ok=true;break;
        }
        if(!fixture&&probe->loaded&&probe->browser&&Clock::now()>=nextPaint){
            probe->browser->GetHost()->Invalidate(PET_VIEW);
            nextPaint=Clock::now()+std::chrono::seconds(1);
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
    const auto stats=Analyze(pixels);
    const auto blocked=probe->blockedResources.load(),methods=probe->blockedMethods.load(),
        failures=probe->resourceFailures.load(),httpErrors=probe->resourceHttpErrors.load(),console=probe->consoleErrors.load();
    const auto diagnostics=probe->Diagnostics();
    rateLimit=probe->Cooldown();if(rateLimit!=0)ok=false;
    probe=nullptr;app=nullptr;
    CefShutdown();
    // Save diagnostic frames even when blank, but never report them as success.
    const bool saved=SaveFrame(dir,pixels);
    std::ofstream status(dir/L"status.txt");
    status<<"sandbox=required\nmode="<<(fixture?"fixture":"overlay")<<"\nprovider_policy="<<(fixture?"fixture-only":compatibility?"compatibility":"restricted")<<"\nhttp="<<http<<"\nload_error="<<loadError
          <<"\nframes="<<frames<<"\nwidth="<<Width<<"\nheight="<<Height
          <<"\nvisible_pixels="<<stats.visible<<"\ntransparent_pixels="<<stats.transparent
          <<"\nnonblack_pixels="<<stats.nonblack<<"\ncolor_range="<<stats.variation
          <<"\nblocked_resources="<<blocked<<"\nblocked_methods="<<methods
          <<"\nresource_failures="<<failures<<"\nresource_http_errors="<<httpErrors
          <<"\nconsole_errors="<<console<<"\n"<<diagnostics
          <<"result="<<(rateLimit!=0?sys32::browser::CooldownState(rateLimit):ok?(saved?"rendered":"write-failed"):(http>=200&&http<300?"no-visible-content":"unavailable"))<<"\n";
    status.close();
    if(rateLimit!=0)return 18;
    if(!ok)return (http==401||http==403||http==429)?15:16;
    return saved&&status.good()?0:17;
}
