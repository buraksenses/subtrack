import { BrandColors } from "@/constants/theme";
import { useRef, useState, type ComponentRef } from "react";
import {
  Alert,
  View,
  ActivityIndicator,
  KeyboardAvoidingView,
  Text,
  TextInput,
  Pressable,
  StyleSheet,
  ScrollView,
  Keyboard,
  Platform,
} from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { SessionEndedError } from "../../services/sessionClient";
import { useSubscriptions } from "../../context/SubscriptionContext";
export default function AuthScreen() {
  const passwordRef = useRef<ComponentRef<typeof TextInput>>(null);
  const { login, sessionNotice } = useSubscriptions();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [register, setRegister] = useState(false);
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    if (busy || !email.trim() || !password) return;
    Keyboard.dismiss();
    setBusy(true);
    try {
      await login(email.trim(), password, register);
    } catch (e) {
      if (!(e instanceof SessionEndedError)) Alert.alert("İşlem başarısız", String(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: BrandColors.background }}>
      <KeyboardAvoidingView style={{flex:1}} behavior={Platform.OS==="android"?"height":undefined}>
      <ScrollView
        contentContainerStyle={s.container}
        automaticallyAdjustKeyboardInsets={Platform.OS === "ios"}
        keyboardDismissMode="on-drag"
        keyboardShouldPersistTaps="handled"
      >
        <View style={s.mark}><Text style={s.markText}>S</Text></View>
        <Text style={s.title}>Subviora</Text>
        <Text style={s.tagline}>Aboneliklerin kontrol altında.</Text>
        <Text style={s.heading}>{register ? "Hesap oluştur" : "Tekrar hoş geldin"}</Text>
        {sessionNotice && <Text accessibilityRole="alert" style={s.notice}>{sessionNotice}</Text>}
        <Text style={s.label}>E-posta</Text>
        <TextInput
          style={s.input}
          placeholder="E-posta"
          placeholderTextColor={BrandColors.textSecondary}
          autoCapitalize="none"
          autoCorrect={false}
          autoComplete="email"
          returnKeyType="next"
          onSubmitEditing={()=>passwordRef.current?.focus()}
          keyboardType="email-address"
          value={email}
          onChangeText={setEmail}
        />
        <Text style={s.label}>Şifre</Text>
        <TextInput
          ref={passwordRef}
          autoComplete={register?"new-password":"current-password"}
          style={s.input}
          placeholder="Şifre"
          placeholderTextColor={BrandColors.textSecondary}
          secureTextEntry
          returnKeyType="done"
          onSubmitEditing={submit}
          value={password}
          onChangeText={setPassword}
        />
        <Pressable style={[s.button,busy&&{opacity:0.65}]} accessibilityRole="button" disabled={busy||!email.trim()||!password} onPress={submit}>
          {busy && <ActivityIndicator color={BrandColors.white}/>}
          <Text style={s.text}>
            {busy ? "Bekleyin..." : register ? "Kayıt ol" : "Giriş yap"}
          </Text>
        </Pressable>
        <Pressable accessibilityRole="button" style={s.link} disabled={busy} onPress={() => setRegister(!register)}>
          <Text style={s.linkText}>
            {register ? "Zaten hesabım var" : "Yeni hesap oluştur"}
          </Text>
        </Pressable>
      </ScrollView>
      </KeyboardAvoidingView>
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
  mark:{width:64,height:64,borderRadius:20,backgroundColor:BrandColors.primary,alignItems:"center",justifyContent:"center"},
  markText:{color:BrandColors.white,fontSize:36,fontWeight:"800"},
  heading:{color:BrandColors.text,fontSize:24,fontWeight:"700",marginTop:12},
  notice:{color:BrandColors.textSecondary,fontSize:14,lineHeight:20},
  label:{color:BrandColors.textSecondary,fontSize:14,fontWeight:"600"},
  link:{minHeight:48,justifyContent:"center",alignItems:"center"},
  linkText:{color:BrandColors.secondary,fontSize:15,fontWeight:"600"},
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
    flexDirection:"row",justifyContent:"center",gap:8,minHeight:56,
  },
});
