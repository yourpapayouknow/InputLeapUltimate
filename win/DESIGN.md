---
product: InputLeap for Windows
platform: Windows 11 / WinUI 3
colors: system
font: system-ui
---

# Overview

InputLeap for Windows is a native Windows 11 keyboard, pointer, clipboard, and file-sharing peer. Preserve original InputLeap information architecture and operation logic where it helps recognition, using contemporary WinUI 3 behavior.

# Colors

Use WinUI 3 system theme resources for all colors, including light, dark, and high-contrast modes. Do not introduce a custom palette.

# Typography

Use the configured Windows system UI display font, Honor Sans when configured. Keep system typography hierarchy; do not hard-code Segoe UI.

# Layout

Use compact, left-aligned layouts. Retain the original information architecture where it maps to Windows. Avoid centered empty space and oversized cards.

# Elevation & Depth

Use the most translucent WinUI 3 materials that remain legible and accessible. Keep native borders and shadows restrained.

# Shapes

Use WinUI 3 system-default corner radii, borders, and control shape language.

# Components

Use native WinUI 3 control states, keyboard navigation, high contrast, and Narrator semantics. Role selection, start/stop, connection, TLS, settings, menus, and tray status must always reflect real runtime state.

# Do's and Don'ts

Do left-align content, retain compact vertical spacing, preserve familiar InputLeap operations with Windows-native commands, and display actual runtime state.

Do not use oversized cards, decorative empty space, centered forms, custom colors, hard-coded Segoe UI, or misleading status indicators.
