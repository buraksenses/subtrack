import { BrandColors } from "@/constants/theme";
import { useState } from "react";
import {
  Alert,
  Text,
  TextInput,
  Pressable,
  StyleSheet,
  ScrollView,
  Keyboard,
  Platform,
} from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { useSubscriptions } from "../../context/SubscriptionContext";
export default function AuthScreen() {
  const { login } = useSubscriptions();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [register, setRegister] = useState(false);
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    if (busy) return;
    Keyboard.dismiss();
    setBusy(true);
    try {
      await login(email.trim(), password, register);
    } catch (e) {
      Alert.alert("İşlem başarısız", String(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: BrandColors.background }}>
      <ScrollView
        contentContainerStyle={s.container}
        automaticallyAdjustKeyboardInsets={Platform.OS === "ios"}
        keyboardDismissMode="on-drag"
        keyboardShouldPersistTaps="handled"
      >
        <Text style={s.title}>Subviora</Text>
        <Text style={s.tagline}>Aboneliklerin kontrol altında.</Text>
        <Text style={s.text}>{register ? "Hesap oluştur" : "Giriş yap"}</Text>
        <TextInput
          style={s.input}
          placeholder="E-posta"
          placeholderTextColor={BrandColors.textSecondary}
          autoCapitalize="none"
          keyboardType="email-address"
          value={email}
          onChangeText={setEmail}
        />
        <TextInput
          style={s.input}
          placeholder="Şifre"
          placeholderTextColor={BrandColors.textSecondary}
          secureTextEntry
          returnKeyType="done"
          onSubmitEditing={Keyboard.dismiss}
          value={password}
          onChangeText={setPassword}
        />
        <Pressable style={s.button} disabled={busy} onPress={submit}>
          <Text style={s.text}>
            {busy ? "Bekleyin..." : register ? "Kayıt ol" : "Giriş yap"}
          </Text>
        </Pressable>
        <Pressable disabled={busy} onPress={() => setRegister(!register)}>
          <Text style={s.text}>
            {register ? "Zaten hesabım var" : "Yeni hesap oluştur"}
          </Text>
        </Pressable>
        <Pressable onPress={Keyboard.dismiss}>
          <Text style={s.text}>Klavyeyi kapat</Text>
        </Pressable>
      </ScrollView>
    </SafeAreaView>
  );
}
const s = StyleSheet.create({
  container: {
    flexGrow: 1,
    justifyContent: "center",
    padding: 24,
    gap: 16,
    backgroundColor: BrandColors.background,
  },
  title: { fontSize: 36, fontWeight: "bold", color: BrandColors.white },
  tagline: { color: BrandColors.textSecondary, fontSize: 16, marginBottom: 12 },
  text: { color: BrandColors.white, fontSize: 16 },
  input: {
    backgroundColor: BrandColors.surface,
    color: BrandColors.white,
    padding: 16,
    borderRadius: 16,
    borderWidth: 1,
    borderColor: BrandColors.border,
  },
  button: {
    backgroundColor: BrandColors.primary,
    padding: 16,
    borderRadius: 12,
    alignItems: "center",
  },
});
