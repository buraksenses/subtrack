import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import AuthScreen from "../components/subtrack/AuthScreen";
import { SubscriptionProvider, useSubscriptions } from "../context/SubscriptionContext";

function AppStack() {
  const { signedIn } = useSubscriptions();
  if (!signedIn) return <AuthScreen />;
  return (
    <>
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
    </>
  );
}

export default function RootLayout(){return <SubscriptionProvider><AppStack /></SubscriptionProvider>;}
