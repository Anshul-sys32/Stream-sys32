#include "provider_policy.h"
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
int main(){return 0;}
