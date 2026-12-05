/**
 * Below are the colors that are used in the app. The colors are defined in the light and dark mode.
 * There are many other ways to style your app. For example, [Nativewind](https://www.nativewind.dev/), [Tamagui](https://tamagui.dev/), [unistyles](https://unistyl.es/), etc.
 */

import "@/global.css";

import { Platform } from "react-native";

export const Colors = {
  light: {
    primary: "#4F46E5",
    secondary: "#818CF8",
    text: "#0F172A",
    background: "#F8FAFC",
    backgroundElement: "#FFFFFF",
    backgroundSelected: "#E0E7FF",
    textSecondary: "#64748B",
    border: "#E2E8F0",
    success: "#059669",
    error: "#DC2626",
  },
  dark: {
    primary: "#818CF8",
    secondary: "#A5B4FC",
    text: "#F8FAFC",
    background: "#0F172A",
    backgroundElement: "#1E293B",
    backgroundSelected: "#312E81",
    textSecondary: "#94A3B8",
    border: "#334155",
    success: "#34D399",
    error: "#F87171",
  },
} as const;

export type ThemeColor = keyof typeof Colors.light & keyof typeof Colors.dark;

export const Fonts = Platform.select({
  ios: {
    /** iOS `UIFontDescriptorSystemDesignDefault` */
    sans: "system-ui",
    /** iOS `UIFontDescriptorSystemDesignSerif` */
    serif: "ui-serif",
    /** iOS `UIFontDescriptorSystemDesignRounded` */
    rounded: "ui-rounded",
    /** iOS `UIFontDescriptorSystemDesignMonospaced` */
    mono: "ui-monospace",
  },
  default: {
    sans: "normal",
    serif: "serif",
    rounded: "normal",
    mono: "monospace",
  },
  web: {
    sans: "var(--font-display)",
    serif: "var(--font-serif)",
    rounded: "var(--font-rounded)",
    mono: "var(--font-mono)",
  },
});

export const Spacing = {
  half: 2,
  one: 4,
  two: 8,
  three: 16,
  four: 24,
  five: 32,
  six: 64,
} as const;

export const BrandColors = {
  primary: "#4F46E5",
  secondary: "#818CF8",
  background: "#0F172A",
  surface: "#1E293B",
  border: "#334155",
  text: "#F8FAFC",
  textSecondary: "#94A3B8",
  primaryText: "#E0E7FF",
  white: "#FFFFFF",
  success: "#34D399",
  error: "#F87171",
} as const;

export const BottomTabInset = Platform.select({ ios: 50, android: 80 }) ?? 0;
export const MaxContentWidth = 800;
