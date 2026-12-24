import { ActivityIndicator, Alert, Pressable, StyleSheet, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { BrandColors as C } from "@/constants/theme";
import { useSubscriptions } from "../context/SubscriptionContext";

export default function SessionStatusScreen() {
  const { status, sessionNotice, restoreSession, forgetSession } = useSubscriptions();
  const loading = status === "initializing";

  return (
    <SafeAreaView style={s.safe}>
      <View style={s.container}>
        {loading ? (
          <>
            <ActivityIndicator size="large" color={C.primary} />
            <Text style={s.title}>Oturum doğrulanıyor</Text>
          </>
        ) : (
          <>
            <Text style={s.title}>Oturum açılamadı</Text>
            <Text accessibilityRole="alert" style={s.message}>{sessionNotice}</Text>
            <Pressable accessibilityRole="button" style={s.button} onPress={() => void restoreSession()}>
              <Text style={s.buttonText}>Tekrar dene</Text>
            </Pressable>
            <Pressable accessibilityRole="button" style={s.secondary} onPress={() => Alert.alert(
              "Oturumu unut",
              "Bu cihazdaki kayıtlı oturumu temizleyeceksin. Sunucudaki oturumun kapatılması garanti edilemez.",
              [
                { text: "Vazgeç", style: "cancel" },
                { text: "Oturumu unut", style: "destructive", onPress: () => void forgetSession() },
              ],
            )}>
              <Text style={s.secondaryText}>Oturumu unut ve giriş yap</Text>
            </Pressable>
          </>
        )}
      </View>
    </SafeAreaView>
  );
}

const s = StyleSheet.create({
  safe: { flex: 1, backgroundColor: C.background },
  container: { flex: 1, justifyContent: "center", padding: 24, gap: 16 },
  title: { fontSize: 24, fontWeight: "700", textAlign: "center", color: C.text },
  message: { fontSize: 16, textAlign: "center", color: C.textSecondary },
  button: { backgroundColor: C.primary, borderRadius: 12, minHeight: 52, justifyContent: "center", alignItems: "center" },
  buttonText: { fontWeight: "600", fontSize: 16, color: C.white },
  secondary: { minHeight: 48, alignItems: "center", justifyContent: "center" },
  secondaryText: { color: C.secondary, fontSize: 15, fontWeight: "600" },
});
