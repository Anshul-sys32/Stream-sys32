#pragma once
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include "provider_policy.h"
#include <algorithm>
#include <atomic>
#include <charconv>
#include <chrono>
#include <cstdint>
#include <ctime>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <locale>
#include <sstream>
#include <string>
namespace sys32::browser {
inline constexpr int64_t MaxUnixSeconds=253402300799LL;
inline int64_t UnixNow(){return std::chrono::duration_cast<std::chrono::seconds>(std::chrono::system_clock::now().time_since_epoch()).count();}
inline int64_t RetryAfterDeadline(std::string_view value,int64_t now){
    while(!value.empty()&&(value.front()==' '||value.front()=='\t'))value.remove_prefix(1);
    while(!value.empty()&&(value.back()==' '||value.back()=='\t'))value.remove_suffix(1);
    now=std::clamp<int64_t>(now,0,MaxUnixSeconds-1);
    if(!value.empty()&&std::all_of(value.begin(),value.end(),[](char c){return c>='0'&&c<='9';})){
        int64_t seconds=0;
        const auto result=std::from_chars(value.data(),value.data()+value.size(),seconds);
        if(result.ec==std::errc::result_out_of_range)return MaxUnixSeconds;
        if(result.ec==std::errc{}&&result.ptr==value.data()+value.size())return now+std::min(std::max<int64_t>(1,seconds),MaxUnixSeconds-now);
    }
    if(value.size()<=128){
        for(const char* format:{"%a, %d %b %Y %H:%M:%S GMT","%A, %d-%b-%y %H:%M:%S GMT","%a %b %d %H:%M:%S %Y"}){
            std::tm date{};
            std::istringstream input{std::string(value)};input.imbue(std::locale::classic());input>>std::get_time(&date,format);
            if(input.fail())continue;
            input>>std::ws;if(!input.eof())continue;
            const auto deadline=_mkgmtime64(&date);
            if(deadline>=0)return std::clamp<int64_t>(deadline,now+1,MaxUnixSeconds);
        }
    }
    return now+std::min<int64_t>(300,MaxUnixSeconds-now);
}
inline bool TrackerHost(std::string_view host){return HostMatches(host,{"tracker.gg",true});}
inline std::string CooldownKey(WebOrigin source){
    if(TrackerHost(source.host))return "tracker.gg";
    if(LoopbackHost(source.host))return "loopback-"+std::string(EffectivePort(source));
    return std::string(source.host);
}
class ProviderCooldown {
    std::filesystem::path path_;
    std::wstring mutexName_;
    std::atomic<int64_t> observed_{0};
    class Lock {
        HANDLE handle_=nullptr;bool acquired_=false;
    public:
        explicit Lock(const std::wstring& name){
            handle_=CreateMutexW(nullptr,FALSE,name.c_str());
            if(handle_){const auto result=WaitForSingleObject(handle_,2000);acquired_=result==WAIT_OBJECT_0||result==WAIT_ABANDONED;}
        }
        ~Lock(){if(acquired_)ReleaseMutex(handle_);if(handle_)CloseHandle(handle_);}
        explicit operator bool()const{return acquired_;}
        Lock(const Lock&)=delete;Lock& operator=(const Lock&)=delete;
    };
    int64_t Read()const{
        std::error_code ec;
        if(!std::filesystem::exists(path_,ec))return ec?-1:0;
        if(std::filesystem::file_size(path_,ec)>32||ec)return -1;
        std::ifstream in(path_);int64_t until=0;
        if(!(in>>until)||until<0||until>MaxUnixSeconds)return -1;
        in>>std::ws;if(!in.eof())return -1;return until;
    }
    bool Write(int64_t until)const{
        auto temp=path_;temp+=L".tmp";
        std::ofstream out(temp,std::ios::trunc);out<<until<<"\n";out.close();
        return out.good()&&MoveFileExW(temp.c_str(),path_.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH)!=FALSE;
    }
public:
    ProviderCooldown(const std::filesystem::path& root,const std::string& key):
        path_(root/("provider-"+key+".until")),mutexName_(L"Local\\SYS32.CEF.Cooldown."+std::wstring(key.begin(),key.end())){}
    // Storage failure stops the renderer rather than sending additional requests.
    int64_t Active(){
        if(observed_.load()<0)return -1;
        Lock lock(mutexName_);if(!lock)return -1;
        const auto stored=Read();if(stored<0)return -1;
        const auto until=std::max(stored,observed_.load());return until>UnixNow()?until:0;
    }
    int64_t Record(std::string_view retryAfter){
        const auto deadline=RetryAfterDeadline(retryAfter,UnixNow());
        Lock lock(mutexName_);if(!lock){observed_=-1;return -1;}
        const auto stored=Read();if(stored<0){observed_=-1;return -1;}
        const auto until=std::max({stored,observed_.load(),deadline});
        if(!Write(until)){observed_=-1;return -1;}
        observed_=until;return until;
    }
};
inline std::string CooldownState(int64_t until){return until<0?"cooldown-storage-error":"rate-limited;until="+std::to_string(until);}
}
