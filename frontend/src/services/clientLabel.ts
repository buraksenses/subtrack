import * as Device from "expo-device";
import { Platform } from "react-native";

// Model only, never the customizable device name or a stable hardware identifier.
export function getClientLabel(): string {
  if (Platform.OS === "web") return "Web";
  const platform = Platform.OS === "ios" ? "iOS" : Platform.OS === "android" ? "Android" : "Mobile";
  const model = (Device.modelName ?? "").replace(/[^a-zA-Z0-9 ._()+-]/g, "").trim();
  return (model ? platform + " - " + model : platform).slice(0, 80).trim();
}
