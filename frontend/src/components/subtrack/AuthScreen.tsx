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
import { api } from "../../services/api";
import { ApiError, SessionEndedError } from "../../services/sessionClient";
import { useSubscriptions } from "../../context/SubscriptionContext";
export default function AuthScreen() {
  const passwordRef = useRef<ComponentRef<typeof TextInput>>(null);
  const { login, sessionNotice } = useSubscriptions();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [mode, setMode] = useState<"login" | "register" | "confirm" | "forgot" | "reset">("login");
  const [code, setCode] = useState("");
  const [notice, setNotice] = useState("");
  const pending = useRef(false);
  const register = mode === "register";
  const needsPassword = mode === "login" || register || mode === "reset";
  const needsCode = mode === "confirm" || mode === "reset";
  const changeMode = (next: typeof mode, message = "") => {
    setMode(next); setPassword(""); setCode(""); setNotice(message);
  };
  const [busy, setBusy] = useState(false);
  const run = async (action: () => Promise<void>) => {
    if (pending.current) return;
    pending.current = true;
    setBusy(true);
    Keyboard.dismiss();
    try { await action(); }
    catch (e) {
      if (!(e instanceof SessionEndedError)) {
        const message = e instanceof ApiError && e.status === 503
          ? "E-posta hizmeti şu anda kullanılamıyor."
          : e instanceof ApiError && e.status === 401
            ? "Giriş başarısız. Bilgilerini ve e-posta doğrulamanı kontrol et."
            : e instanceof Error ? e.message : "Tekrar deneyin.";
        Alert.alert("İşlem başarısız", message);
      }
    } finally {
      pending.current = false;
      setBusy(false);
    }
  };
  const canSubmit = !!email.trim() && (!needsPassword || !!password) && (!needsCode || !!code.trim());
  const submit = () => {
    if (!canSubmit) return;
    void run(async () => {
      const address = email.trim();
      if (mode === "confirm") {
        await api("/auth/confirmEmail", "POST", { email: address, code: code.trim() });
        changeMode("login", "E-postan doğrulandı. Giriş yapabilirsin.");
      } else if (mode === "forgot") {
        await api("/auth/forgotPassword", "POST", { email: address });
        changeMode("reset", "Uygun bir hesap varsa sıfırlama kodu gönderildi.");
      } else if (mode === "reset") {
        await api("/auth/resetPassword", "POST", { email: address, resetCode: code.trim(), newPassword: password });
        changeMode("login", "Şifren değiştirildi. Yeni şifrenle giriş yap.");
      } else {
        const result = await login(address, password, register);
        if (result === "confirmation-required")
          changeMode("confirm", "E-postana gönderilen doğrulama kodunu gir.");
      }
    });
  };
  const resend = () => {
    if (!email.trim()) return;
    void run(async () => {
      await api("/auth/resendConfirmationEmail", "POST", { email: email.trim() });
      setNotice("Uygun bir hesap varsa doğrulama kodu gönderildi.");
    });
  };
  const heading = { login: "Tekrar hoş geldin", register: "Hesap oluştur", confirm: "E-postanı doğrula", forgot: "Şifreni unuttun mu?", reset: "Yeni şifre belirle" }[mode];
  const button = { login: "Giriş yap", register: "Kayıt ol", confirm: "Doğrula", forgot: "Kod gönder", reset: "Şifreyi değiştir" }[mode];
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
        <Text style={s.heading}>{heading}</Text>
        {sessionNotice && <Text accessibilityRole="alert" style={s.notice}>{sessionNotice}</Text>}
        {!!notice && <Text accessibilityRole="alert" style={s.notice}>{notice}</Text>}
        <Text style={s.label}>E-posta</Text>
        <TextInput
          style={s.input}
          placeholder="E-posta"
          placeholderTextColor={BrandColors.textSecondary}
          autoCapitalize="none"
          autoCorrect={false}
          autoComplete="email"
          returnKeyType="next"
          onSubmitEditing={()=>needsPassword && !needsCode ? passwordRef.current?.focus() : undefined}
          editable={!busy}
          maxLength={256}
          keyboardType="email-address"
          value={email}
          onChangeText={setEmail}
        />
        {needsCode && <>
          <Text style={s.label}>E-posta kodu</Text>
          <TextInput style={s.input} placeholder="E-postadaki kodu yapıştır" placeholderTextColor={BrandColors.textSecondary}
            autoCapitalize="none" autoCorrect={false} editable={!busy} maxLength={4096}
            value={code} onChangeText={setCode} secureTextEntry />
        </>}
        {needsPassword && <>
        <Text style={s.label}>{mode === "reset" ? "Yeni şifre" : "Şifre"}</Text>
        <TextInput
          ref={passwordRef}
          autoComplete={register || mode === "reset" ? "new-password":"current-password"}
          editable={!busy}
          style={s.input}
          placeholder="Şifre"
          placeholderTextColor={BrandColors.textSecondary}
          secureTextEntry
          returnKeyType="done"
          onSubmitEditing={submit}
          value={password}
          onChangeText={setPassword}
        />
        </>}
        <Pressable style={[s.button,busy&&{opacity:0.65}]} accessibilityRole="button" disabled={busy||!canSubmit} onPress={submit}>
          {busy && <ActivityIndicator color={BrandColors.white}/>}
          <Text style={s.text}>
            {busy ? "Bekleyin..." : button}
          </Text>
        </Pressable>
        {mode === "login" ? <>
          <Pressable accessibilityRole="button" style={s.link} disabled={busy} onPress={() => changeMode("register")}>
            <Text style={s.linkText}>Yeni hesap oluştur</Text>
          </Pressable>
          <Pressable accessibilityRole="button" style={s.link} disabled={busy} onPress={() => changeMode("forgot")}>
            <Text style={s.linkText}>Şifremi unuttum</Text>
          </Pressable>
          <Pressable accessibilityRole="button" style={s.link} disabled={busy} onPress={() => changeMode("confirm")}>
            <Text style={s.linkText}>E-postamı doğrula</Text>
          </Pressable>
        </> : <>
          {mode === "confirm" && <Pressable accessibilityRole="button" style={s.link} disabled={busy || !email.trim()} onPress={resend}>
            <Text style={s.linkText}>Kodu yeniden gönder</Text>
          </Pressable>}
          {mode === "reset" && <Pressable accessibilityRole="button" style={s.link} disabled={busy} onPress={() => changeMode("forgot")}>
            <Text style={s.linkText}>Yeni kod iste</Text>
          </Pressable>}
          <Pressable accessibilityRole="button" style={s.link} disabled={busy} onPress={() => changeMode("login")}>
            <Text style={s.linkText}>Giriş ekranına dön</Text>
          </Pressable>
        </>}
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
