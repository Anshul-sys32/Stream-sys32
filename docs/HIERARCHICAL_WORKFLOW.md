# Fixed-viewport Studio navigation (v0.5.2)

The Windows shell is a four-row native WPF Grid with layout rounding and pixel snapping. Menu and quick actions occupy row one; row two contains Capture & Relay, Scene hierarchy, Audio & Filters, Broadcast and session telemetry. A star-sized body contains the resizable scene/source dock, adaptive preview and inspector/destination/chat dock; the footer keeps navigation, Go Live / Stop and status accessible. No outer workspace ScrollViewer. Only component lists scroll inside Studio; setup/detail pages retain bounded scrolling.

File, Edit, View, Scene, Tools, Settings and Help use native WPF menus. Ctrl+, opens the in-window six-category Settings overlay using existing pages, not cloned controls. All settings returns to the existing category design; Close settings returns to Studio. This is an in-window overlay, not an independent OS modal. Route, destination and preflight validation are unchanged. Session-locked settings remain unavailable while live. Footer Back/Continue still works.

The source tree groups existing ordered layers by type without changing layer order. Add Source opens the corresponding editor dialog or connection setup. Visibility, reorder, transform, crop, camera radius and dock-local lock actions operate on validated saved layouts while idle. Locks are scoped by scene, orientation and source name/type for the UI session; they are not engine permissions. Guides are structural preview annotations, never encoded. No live edit can bypass approved-app capture.

Validation: named-control preservation; Windows build and installer regression measuring actual WPF root bounds at compact and larger logical client sizes. Physical monitor and DPI visual validation remains required.
