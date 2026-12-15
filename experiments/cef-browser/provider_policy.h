#pragma once
#include <string_view>
#include <array>

namespace sys32::browser {
// Immutable, reviewed provider profiles. No remote policy downloads, wildcards
// matching arbitrary domains, or user-supplied policy files in this prototype.
// Future providers can declare their own navigation and resource origins.
struct ResourceOrigin {
    std::string_view host;
    bool includeSubdomains;
};
struct ProviderPolicy {
    std::string_view id;
    std::string_view navigationHost;
    std::string_view navigationPath;
    std::array<ResourceOrigin,4> resources;
};
inline constexpr ProviderPolicy Tracker{
    "tracker.gg","tracker.gg","/overlays/overlay/",
    {{{"tracker.gg",true},{"trackercdn.com",true},{"fonts.gstatic.com",false},{"fonts.googleapis.com",false}}}
};
constexpr bool HostMatches(std::string_view host,ResourceOrigin rule){
    return host==rule.host||(rule.includeSubdomains&&host.size()>rule.host.size()+1&&
        host.ends_with(rule.host)&&host[host.size()-rule.host.size()-1]=='.');
}
constexpr bool ResourceAllowed(const ProviderPolicy& policy,std::string_view scheme,
    std::string_view host,std::string_view port,bool credentials){
    if(scheme!="https"||credentials||(!port.empty()&&port!="443"))return false;
    for(const auto& rule:policy.resources)if(HostMatches(host,rule))return true;
    return false;
}
constexpr bool NavigationAllowed(const ProviderPolicy& policy,std::string_view scheme,
    std::string_view host,std::string_view port,bool credentials,std::string_view path){
    return ResourceAllowed(policy,scheme,host,port,credentials)&&
        (host==policy.navigationHost||host=="www.tracker.gg")&&
        path.starts_with(policy.navigationPath)&&path.size()>policy.navigationPath.size();
}
constexpr bool MethodAllowed(std::string_view method){return method=="GET"||method=="HEAD";}
// Permit ordinary fetch/XHR requests only to the official API, not arbitrary
// write methods, analytics hosts, page navigations or CDN endpoints.
constexpr bool ApiMethodAllowed(std::string_view method,std::string_view host,bool xhr){
    const bool own=host=="tracker.gg"||host=="www.tracker.gg"||host=="api.tracker.gg";
    return MethodAllowed(method)||(own&&(method=="OPTIONS"||(xhr&&method=="POST")));
}
// Compatibility permits normal web resource requests, not arbitrary OS
// protocols or access to literal LAN addresses. Chromium still enforces its
// normal TLS, CORS, mixed-content and local-network security policies.
constexpr bool LoopbackHost(std::string_view host){
    return host=="localhost"||host=="127.0.0.1"||host=="[::1]"||host=="::1";
}
constexpr bool PublicDns(std::string_view host){
    if(host.size()>253||host.find('.')==std::string_view::npos||host.starts_with('.')||host.ends_with('.')||
        host.ends_with(".local")||host.ends_with(".localhost")||host.ends_with(".internal")||host.ends_with(".lan")||host.ends_with(".home"))return false;
    const auto last=host.substr(host.rfind('.')+1);
    bool alpha=false;
    for(char c:last)if(c>='a'&&c<='z')alpha=true;
    if(!alpha)return false;
    for(char c:host)if(!((c>='a'&&c<='z')||(c>='0'&&c<='9')||c=='.'||c=='-'))return false;
    return true;
}
struct WebOrigin {
    std::string_view scheme,host,port;
    bool credentials;
};
constexpr std::string_view EffectivePort(WebOrigin o){
    return !o.port.empty()?o.port:o.scheme=="https"?"443":"80";
}
constexpr bool SameOrigin(WebOrigin a,WebOrigin b){
    return !a.credentials&&!b.credentials&&a.scheme==b.scheme&&a.host==b.host&&EffectivePort(a)==EffectivePort(b);
}
constexpr bool ValidWebOrigin(WebOrigin o){
    return !o.credentials&&((LoopbackHost(o.host)&&(o.scheme=="https"||o.scheme=="http"))||(o.scheme=="https"&&PublicDns(o.host)));
}
constexpr bool CompatibilityResource(WebOrigin target,WebOrigin source){
    return ValidWebOrigin(source)&&ValidWebOrigin(target)&&(!LoopbackHost(target.host)||SameOrigin(target,source));
}
constexpr bool CompatibilityMethod(std::string_view method,bool navigation){
    return MethodAllowed(method)||(!navigation&&(method=="POST"||method=="OPTIONS"||method=="PUT"||method=="PATCH"||method=="DELETE"));
}
constexpr char Lower(char c){return c>='A'&&c<='Z'?static_cast<char>(c-'A'+'a'):c;}
constexpr bool ContainsInsensitive(std::string_view text,std::string_view word){
    if(word.size()>text.size())return false;
    for(size_t i=0;i<=text.size()-word.size();++i){
        bool same=true;
        for(size_t j=0;j<word.size();++j)if(Lower(text[i+j])!=word[j]){same=false;break;}
        if(same)return true;
    }
    return false;
}
// This is only a conservative display-text readiness heuristic. Never scrape,
// log, transmit or extract user stats, and never treat a challenge as ready.
constexpr bool WidgetTextReady(std::string_view text){
    if(text.size()>65536||ContainsInsensitive(text,"loading")||
        ContainsInsensitive(text,"please wait")||ContainsInsensitive(text,"verify you")||
        ContainsInsensitive(text,"checking your browser")||ContainsInsensitive(text,"access denied")||
        ContainsInsensitive(text,"just a moment")||ContainsInsensitive(text,"something went wrong")||
        ContainsInsensitive(text,"failed to load"))return false;
    for(char c:text)if(static_cast<unsigned char>(c)>32)return true;
    return false;
}
// A visual heuristic, not proof of identity or valid stats. Count real
// non-black visible pixels separately from alpha/background contrast.
constexpr bool VisibleContent(int visible,int nonblack,int variation){
    return visible>=100&&nonblack>=100&&variation>=16;
}
}
