import { BrandColors } from "@/constants/theme";
import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { SubscriptionProvider, useSubscriptions } from "../context/SubscriptionContext";

function AppStack() {
  const { status, signedIn } = useSubscriptions();
  return (
    <>
      <StatusBar style="light" />

      <Stack
        screenOptions={{
          headerStyle: {
            backgroundColor: BrandColors.background,
          },
          headerTintColor: BrandColors.white,
          contentStyle: {
            backgroundColor: BrandColors.background,
          },
        }}
      >
        <Stack.Protected guard={status === "initializing" || status === "unavailable"}>
          <Stack.Screen name="session-status" options={{ headerShown: false }} />
        </Stack.Protected>
        <Stack.Protected guard={status === "unauthenticated"}>
          <Stack.Screen name="login" options={{ headerShown: false }} />
        </Stack.Protected>
        <Stack.Protected guard={signedIn}>
          <Stack.Screen
            name="index"
            options={{
              headerShown: false,
            }}
          />

          <Stack.Screen name="settings" options={{ title: "Ayarlar" }} />
          <Stack.Screen name="sessions" options={{ title: "Aktif oturumlar" }} />
          <Stack.Screen
            name="add-subscription"
            options={{
              title: "Yeni Abonelik",
              presentation: "modal",
            }}
          />
        </Stack.Protected>
      </Stack>
    </>
  );
}

export default function RootLayout() {
  return <SubscriptionProvider><AppStack /></SubscriptionProvider>;
}

