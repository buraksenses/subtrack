import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { SubscriptionProvider } from "../context/SubscriptionContext";

export default function RootLayout() {
  return (
    <SubscriptionProvider>
      <StatusBar style="light" />

      <Stack
        screenOptions={{
          headerStyle: {
            backgroundColor: "#0F172A",
          },
          headerTintColor: "#FFFFFF",
          contentStyle: {
            backgroundColor: "#0F172A",
          },
        }}
      >
        <Stack.Screen
          name="index"
          options={{
            headerShown: false,
          }}
        />

        <Stack.Screen
          name="add-subscription"
          options={{
            title: "Yeni Abonelik",
            presentation: "modal",
          }}
        />
      </Stack>
    </SubscriptionProvider>
  );
}
