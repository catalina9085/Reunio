import type { TextStyle, ViewStyle } from "react-native";

export const colors = {
  background: "#F5F7F4",
  surface: "#FFFFFF",
  text: "#1B241D",
  secondaryText: "#667068",
  border: "#E3E8E1",
  muted: "#EDF1EC",

  primary: "#2F7A52",
  primaryDark: "#25613F",
  primaryLight: "#E6F2EA",

  // Semantic colours used for markers, badges and filters.
  lost: "#D64545",
  lostLight: "#FCECEC",
  found: "#2F74C0",
  foundLight: "#E9F1FB",
  ngo: "#2F7A52",
  ngoLight: "#E6F2EA",
  clinic: "#7B57C2",
  clinicLight: "#F0EAFA",

  warning: "#A66A0A",
  warningLight: "#FFF4DE",
  danger: "#C53030",
  dangerLight: "#FDEDED",

  white: "#FFFFFF",
  overlay: "rgba(20, 28, 22, 0.45)",
} as const;

export const spacing = {
  xs: 4,
  sm: 8,
  md: 12,
  lg: 16,
  xl: 24,
  xxl: 32,
} as const;

export const radius = {
  sm: 10,
  md: 14,
  lg: 20,
  pill: 999,
} as const;

export const typography = {
  largeTitle: { fontSize: 30, lineHeight: 36, fontWeight: "800", letterSpacing: -0.5 },
  title: { fontSize: 22, lineHeight: 28, fontWeight: "800", letterSpacing: -0.3 },
  heading: { fontSize: 18, lineHeight: 24, fontWeight: "700" },
  subheading: { fontSize: 16, lineHeight: 22, fontWeight: "700" },
  body: { fontSize: 15, lineHeight: 22, fontWeight: "400" },
  bodyStrong: { fontSize: 15, lineHeight: 22, fontWeight: "600" },
  caption: { fontSize: 13, lineHeight: 18, fontWeight: "400" },
  label: { fontSize: 13, lineHeight: 18, fontWeight: "600" },
  micro: { fontSize: 11, lineHeight: 14, fontWeight: "800", letterSpacing: 0.6 },
} satisfies Record<string, TextStyle>;

export const shadows = {
  card: {
    shadowColor: "#1B241D",
    shadowOpacity: 0.06,
    shadowRadius: 10,
    shadowOffset: { width: 0, height: 3 },
    elevation: 2,
  },
  raised: {
    shadowColor: "#1B241D",
    shadowOpacity: 0.14,
    shadowRadius: 16,
    shadowOffset: { width: 0, height: 6 },
    elevation: 6,
  },
} satisfies Record<string, ViewStyle>;

/** Minimum comfortable touch target. */
export const TOUCH_TARGET = 44;
