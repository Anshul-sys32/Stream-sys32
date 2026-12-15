# Studio appearance

## Icon system

Native vector icons supplement readable labels on Windows and Android. The concept designs inform action icons, platform marks, live metrics, destination cards, editor tools, navigation, sharing and chat. Recognized ingest hosts and viewer-link domains determine platform marks; ambiguous or custom hosts use a generic link mark. No additional UI library, icon font or animation loop is needed. Icons do not introduce unimplemented pause/restart controls.

## Studio violet (default)

The purple/navy concept design informs the default visual system on Windows and the Android relay. The existing brand artwork, navigation structure, streaming behavior and Android Start relay / Stop relay footer layout remain unchanged.

| Token | Color | Purpose |
| --- | --- | --- |
| Canvas | #0A0818 | Main workspace |
| Surface | #17122F | Navigation and status cards |
| Field | #0F0B24 | Inputs and recessed controls |
| Border | #7068A8 | Control and card boundaries |
| Ink | #F8F5FF | Primary text |
| Muted | #BFB8E0 | Secondary text |
| Accent | #C58CFF | Focus, icons and progress |
| Primary | #7043D8 | Primary actions, with white text |
| Success | #5CF0B0 | Ready/protected states |
| Warning | #FFC86B | Attention |
| Danger | #B93E49 | Destructive/stop actions |

Hierarchical cards, back navigation, rounded inputs, restrained violet accents and consistent typography are shared across setup, settings, destinations and monitoring. Cards, the sidebar and the window background use static gradients derived from the selected palette (`StudioPalette.Derive`), and primary actions, the selected sidebar item, checked boxes, sliders and the workflow progress bar use an "aurora" gradient from the primary color to a second hue. Derived colors keep the same contrast rules as the base tokens and are covered by the palette tests. Hover feedback is a brief 120 ms lift; there is no blur, bloom, shader effect or continuously animated background. Status colors always accompany text. The original logo, actual video preview and black composition canvas keep their own colors.

Windows: Settings → Appearance & themes provides Studio violet, Studio teal (the previous default), Daylight, Midnight blue and Warm graphite. The saved `studio` selection now means violet, and users can choose Studio teal to restore the former look. Previously selected light, midnight and graphite themes retain their palettes. The Android relay uses the violet default; theme selection remains a Windows feature.

The independent comments windows and the layout editor inherit the selected palette and control templates when opened. Desktop palettes are centralized in StudioCore; Android resources mirror the default colors and style native controls/dialogs. Primary actions and focus indicators use separate tokens for contrast. Automated checks cover palette contrast; real Windows/Android rendering, keyboard focus, small displays, DPI scaling and high-contrast behavior require manual verification. This is a theme implementation, not a claim that every feature or layout shown in the conceptual mockups exists.

## Icon-first live dashboard

Monitoring & Controls now uses the reference's three-column, nine-action tile layout with large centered vector icons and readable labels. Capture preview and additional tools are separate pages reached from the dashboard and returned from using Back. The main page keeps actual session state, destination rows and microphone/scene warnings. Unavailable controls remain visible but disabled; no fake status, preview or statistics are shown. This changes the dashboard layout, not its streaming implementation.

## Desktop workspace layout and Studio crimson

The desktop uses a compact persistent sidebar and a Home page, with the existing sequential setup and nested settings pages preserved. The live overview puts the opt-in preview, actual destination rows, nine icon actions and configured upload/encoder estimates side by side. Configuration shortcuts are locked while capture is active; deeper controls remain on dedicated pages. Studio crimson is an optional theme inspired by the red concept sheets. Studio violet remains the default. No fake telemetry, unsupported control, or sample platform account is shown.

## Interaction polish and accessibility pass

- Buttons, mode cards, navigation cards, checkboxes and theme choices share a keyboard-only focus ring (`StudioFocusVisual`, a 2 px accent outline). It appears for Tab/arrow navigation, not mouse clicks.
- Text boxes, password boxes and combo boxes have a hover border, and focused text inputs show a second inset accent edge without moving the text.
- Compact buttons gain a hover fill and a pressed state.
- The smallest text (10-11 px) is one step larger (11-12 px) across the Studio shell, telemetry chips, inspector labels and status line.
- Live dashboard destination rows add a status dot that repeats the state color, with dividers between rows. The state text is unchanged, so color is never the only signal.
- Source-row buttons in the studio dock say what a click does (Hide/Show, Lock/Unlock) and have descriptive tooltips and automation names.

These changes were made without a Windows build. Verify rendering, keyboard focus, DPI scaling and high-contrast behavior manually.
