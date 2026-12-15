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
    std::array<ResourceOrigin,3> resources;
};
inline constexpr ProviderPolicy Tracker{
    "tracker.gg","tracker.gg","/overlays/overlay/",
    {{{"tracker.gg",true},{"trackercdn.com",true},{"fonts.gstatic.com",false}}}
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
// A visual heuristic, not proof of identity or valid stats. Count real
// non-black visible pixels separately from alpha/background contrast.
constexpr bool VisibleContent(int visible,int nonblack,int variation){
    return visible>=100&&nonblack>=100&&variation>=16;
}
}
