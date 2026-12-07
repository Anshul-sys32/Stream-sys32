# Studio navigation design

Inspired by GNOME HIG hierarchical navigation and progressive disclosure, HandBrake's focused task setup, and OBS's separation of scenes and live controls. Original Stream-sys32 styling and streaming architecture are retained.

Direct Stream opens Inputs immediately. Phone Relay and Dedicated Network open a route-specific connection page, then Inputs. Back returns to the parent page. Advanced settings, destination details, and monitoring diagnostics open separate cards instead of expanding inline. The existing actual value selectors (devices, formats, etc.) are retained for accurate selection; navigation never uses dropdowns. Android manual pairing opens a separate page.

References: https://developer.gnome.org/hig/guidelines/navigation.html ; https://developer.gnome.org/hig/principles.html ; https://handbrake.fr/docs/en/latest/introduction/quick-start.html ; https://obsproject.com/kb/obs-studio-overview .

Validation: XAML structural scan and named-control preservation; CI build and smoke tests; manual navigation/device testing still required.
