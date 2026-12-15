#include "provider_policy.h"
#include "provider_cooldown.h"
using namespace sys32::browser;
static_assert(ResourceAllowed(Tracker,"https","trackercdn.com","",false));
static_assert(ResourceAllowed(Tracker,"https","cdn.trackercdn.com","443",false));
static_assert(ResourceAllowed(Tracker,"https","fonts.gstatic.com","",false));
static_assert(ResourceAllowed(Tracker,"https","api.tracker.gg","",false));
static_assert(!ResourceAllowed(Tracker,"https","static.cloudflareinsights.com","",false));
static_assert(!ResourceAllowed(Tracker,"https","trackercdn.com.example.com","",false));
static_assert(!ResourceAllowed(Tracker,"https","nottrackercdn.com","",false));
static_assert(!ResourceAllowed(Tracker,"https","foo.fonts.gstatic.com","",false));
static_assert(!ResourceAllowed(Tracker,"https","127.0.0.1","",false));
static_assert(!ResourceAllowed(Tracker,"http","trackercdn.com","",false));
static_assert(!ResourceAllowed(Tracker,"https","trackercdn.com","444",false));
static_assert(!ResourceAllowed(Tracker,"https","trackercdn.com","",true));
static_assert(NavigationAllowed(Tracker,"https","tracker.gg","",false,"/overlays/overlay/test"));
static_assert(!NavigationAllowed(Tracker,"https","tracker.gg","",false,"/overlays/overlay/"));
static_assert(!NavigationAllowed(Tracker,"https","tracker.gg","",false,"/overlays/editor/test"));
static_assert(!NavigationAllowed(Tracker,"https","trackercdn.com","",false,"/overlays/overlay/test"));
static_assert(MethodAllowed("GET")&&MethodAllowed("HEAD")&&!MethodAllowed("POST"));
static_assert(!VisibleContent(859,0,96));
static_assert(!VisibleContent(57600,57600,0));
static_assert(!VisibleContent(0,0,0));
static_assert(VisibleContent(1600,1600,255));
static_assert(ResourceAllowed(Tracker,"https","fonts.googleapis.com","",false));
static_assert(ApiMethodAllowed("OPTIONS","api.tracker.gg",true));
static_assert(ApiMethodAllowed("POST","api.tracker.gg",true));
static_assert(!ApiMethodAllowed("POST","api.tracker.gg",false));
static_assert(!ApiMethodAllowed("DELETE","api.tracker.gg",true));
static_assert(!ApiMethodAllowed("POST","trackercdn.com",true));
static_assert(!ApiMethodAllowed("POST","firebase.googleapis.com",true));
static_assert(!WidgetTextReady("Loading..."));
static_assert(!WidgetTextReady("Rank\nLOADING"));
static_assert(!WidgetTextReady("Please wait"));
static_assert(!WidgetTextReady("Just a moment..."));
static_assert(!WidgetTextReady("  \r\n"));
static_assert(WidgetTextReady("PLATINUM 1\n51%\nK/D"));
static_assert(ApiMethodAllowed("POST","tracker.gg",true));
static_assert(ApiMethodAllowed("POST","www.tracker.gg",true));
static_assert(ApiMethodAllowed("OPTIONS","api.tracker.gg",false));
static_assert(!ApiMethodAllowed("POST","tracker.gg",false));
static_assert(!ApiMethodAllowed("POST","tracker.gg.example.com",true));
static_assert(!ApiMethodAllowed("OPTIONS","trackercdn.com",false));
constexpr WebOrigin remote{"https","tracker.gg","",false};
constexpr WebOrigin local{"http","localhost","9000",false};
static_assert(CompatibilityResource({"https","firebase.googleapis.com","",false},remote));
static_assert(CompatibilityResource({"https","fonts.googleapis.com","",false},remote));
static_assert(!CompatibilityResource({"https","192.168.1.1","",false},remote));
static_assert(!CompatibilityResource({"https","169.254.169.254","",false},remote));
static_assert(!CompatibilityResource({"https","[::1]","",false},remote));
static_assert(!CompatibilityResource({"http","localhost","9000",false},remote));
static_assert(!CompatibilityResource({"https","host.local","",false},remote));
static_assert(!CompatibilityResource({"https","cdn.example.com","",true},remote));
static_assert(!CompatibilityResource({"file","","",false},remote));
static_assert(!CompatibilityResource({"http","cdn.example.com","",false},remote));
static_assert(CompatibilityResource(local,local));
static_assert(!CompatibilityResource({"http","localhost","9001",false},local));
static_assert(CompatibilityMethod("POST",false)&&CompatibilityMethod("OPTIONS",false)&&!CompatibilityMethod("POST",true));
static_assert(!CompatibilityMethod("CONNECT",false)&&!CompatibilityMethod("TRACE",false));
int main(){
    using namespace sys32::browser;
    const int64_t now=784111700;
    if(RetryAfterDeadline("120",now)!=now+120||RetryAfterDeadline("",now)!=now+300||
       RetryAfterDeadline("0",now)!=now+1||RetryAfterDeadline("Sun, 06 Nov 1994 08:49:37 GMT",now)!=784111777||
       RetryAfterDeadline("invalid",now)!=now+300||RetryAfterDeadline("9999999999999999999999",now)!=MaxUnixSeconds)return 1;
    if(CooldownKey({"https","api.tracker.gg","",false})!="tracker.gg"||
       CooldownKey({"https","www.tracker.gg","",false})!="tracker.gg"||
       CooldownKey({"https","example.com","",false})!="example.com")return 2;
    return 0;
}
