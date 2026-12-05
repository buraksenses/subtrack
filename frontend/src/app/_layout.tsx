import { BrandColors } from "@/constants/theme";
import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import AuthScreen from "../components/subtrack/AuthScreen";
import { SubscriptionProvider, useSubscriptions } from "../context/SubscriptionContext";

function AppStack() {
  const { signedIn } = useSubscriptions();
  if (!signedIn) return <><StatusBar style="light" /><AuthScreen /></>;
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
        <Stack.Screen
          name="index"
          options={{
            headerShown: false,
          }}
        />

        <Stack.Screen name="settings" options={{title:"Ayarlar"}} />
        <Stack.Screen
          name="add-subscription"
          options={{
            title: "Yeni Abonelik",
            presentation: "modal",
          }}
        />
      </Stack>
    </>
  );
}

export default function RootLayout(){return <SubscriptionProvider><AppStack /></SubscriptionProvider>;}
