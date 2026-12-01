# MONODROP visual system

Direction: a compact monochrome music instrument. The artwork and media lead; controls stay quiet until needed.

## Tokens and hierarchy

`Resources/DesignTokens.xaml` owns the palette, radii, spacing, buttons, fields, lists and scrollbar. Use an 8 px spacing rhythm with 4 px adjustments. Background and sidebar are distinct; surfaces use fill before borders. The white accent is reserved for selection and the primary action. The original logo remains unchanged.

The main composition stops growing at 1320 device independent pixels and stays centered on large monitors; narrower windows use the available width and stack the media options.

## Motion

The environmental wave fills the background with WPF vector geometry, built once and moved with transforms. It pauses when minimized or Windows reduced motion is active. The settings checkbox hides the wave and stops its animation. Page and media entrances use short opacity transitions, and manual segmented control changes slide their indicators. Controls remain readable from the first animation frame.

## Interaction rules

The empty state occupies one compact row. Analysis is asynchronous and shows an indeterminate activity bar; it never implies download progress. A click on Analyze joins an automatic analysis already in progress; only a manual analysis uses that button to cancel. The paste action lives in the URL field. A detected host is displayed locally without network requests. The output directory stays on the home screen. A playlist is presented as individual selectable tracks; unavailable tracks remain disabled. Download completion shows a short toast; a completed file can be deleted from the queue after confirmation and path validation. Selected rows remain monochrome. The main scrollbar is a narrow, rounded WPF track.

## Sources adapted for WPF

- [UI/UX Pro Max](https://github.com/nextlevelbuilder/ui-ux-pro-max-skill): prioritize accessibility, interaction, performance and hierarchy before decorative styling.
- [Impeccable](https://github.com/pbakaus/impeccable): remove generic nested cards, glow halos and gratuitous borders; critique rendered screens.
- [Windows Native](https://github.com/Destro01400/windows-native): use transforms and opacity for motion, respect system animation settings and release animation clocks.
- [.NET Skills](https://github.com/dotnet/skills): preserve working behavior during UI refactoring and measure before claiming performance gains.

The Avalonia skill was inspected but does not apply to this WPF application. The Claude-specific .NET Agent Kit was used only as architectural reference; no agent hooks or scripts were installed.
