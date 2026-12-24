import { useState } from "react";
import { useRouter } from "expo-router";
import { Alert, Pressable, StyleSheet, Text, View, ScrollView } from "react-native";
import { BrandColors as C } from "@/constants/theme";
import { SessionEndedError, SessionStorageError } from "../services/sessionClient";
import { useSubscriptions } from "../context/SubscriptionContext";

export default function SettingsScreen() {
  const { logout, logoutAll, deleteAccount } = useSubscriptions();
  const router = useRouter();
  const [busy, setBusy] = useState<"logout" | "all" | "delete" | null>(null);

  const signOut = (all: boolean) => Alert.alert(
    all ? "Tüm oturumlardan çık" : "Çıkış yap",
    all ? "Diğer cihazlardaki oturumların da kapatılacak." : "Bu cihazdaki oturumunu kapatmak istiyor musun?",
    [
      { text: "Vazgeç", style: "cancel" },
      { text: "Çıkış yap", style: "destructive", onPress: async () => {
        setBusy(all ? "all" : "logout");
        try { await (all ? logoutAll() : logout()); }
        catch (error) {
          if (error instanceof SessionStorageError) {
            Alert.alert("Depolama hatası", "Güvenli depodaki token temizlenemedi. Lütfen tekrar deneyin.");
            return;
          }
          Alert.alert("Çıkış doğrulanamadı", "Bu cihazdan çıkış yapıldı ancak sunucudaki oturumların kapatıldığı doğrulanamadı. Yeniden giriş yaparak oturumlarını kontrol edebilirsin.");
        } finally { setBusy(null); }
      } },
    ],
  );

  const remove = () => Alert.alert("Hesabı sil", "Hesabın ve tüm aboneliklerin kalıcı olarak silinecek.", [
    { text: "Vazgeç", style: "cancel" },
    { text: "Hesabı sil", style: "destructive", onPress: async () => {
      setBusy("delete");
      try { await deleteAccount(); }
      catch (e) { if (!(e instanceof SessionEndedError)) Alert.alert("Hata", String(e)); }
      finally { setBusy(null); }
    } },
  ]);

  return (
    <ScrollView contentContainerStyle={s.container}>
      <Text style={s.heading}>Oturum</Text>
      <View style={s.card}>
        <Pressable accessibilityRole="button" disabled={busy !== null} style={s.row} onPress={() => router.push("/sessions")}>
          <Text style={s.text}>Aktif oturumlar</Text><Text style={s.text}>›</Text>
        </Pressable>
        <View style={s.divider} />
        <Pressable accessibilityRole="button" disabled={busy !== null} style={s.row} onPress={() => signOut(false)}>
          <Text style={s.text}>{busy === "logout" ? "Çıkış yapılıyor..." : "Bu cihazdan çıkış yap"}</Text><Text style={s.text}>›</Text>
        </Pressable>
        <View style={s.divider} />
        <Pressable accessibilityRole="button" disabled={busy !== null} style={s.row} onPress={() => signOut(true)}>
          <Text style={s.text}>{busy === "all" ? "Çıkış yapılıyor..." : "Tüm cihazlardan çıkış yap"}</Text><Text style={s.text}>›</Text>
        </Pressable>
      </View>
      <Text style={s.heading}>Hesap yönetimi</Text>
      <View style={s.card}>
        <Pressable accessibilityRole="button" disabled={busy !== null} style={s.row} onPress={remove}>
          <Text style={s.danger}>{busy === "delete" ? "Siliniyor..." : "Hesabı sil"}</Text><Text style={s.danger}>›</Text>
        </Pressable>
      </View>
      <Text style={s.hint}>Hesap silme işlemi geri alınamaz.</Text>
    </ScrollView>
  );
}

const s = StyleSheet.create({
  container: { padding: 24, gap: 12 },
  heading: { color: C.textSecondary, fontSize: 13, fontWeight: "600", marginTop: 16 },
  card: { backgroundColor: C.surface, borderRadius: 16, borderWidth: 1, borderColor: C.border },
  row: { minHeight: 60, padding: 16, flexDirection: "row", justifyContent: "space-between", alignItems: "center" },
  divider: { height: StyleSheet.hairlineWidth, backgroundColor: C.border, marginHorizontal: 16 },
  text: { color: C.text, fontSize: 16 },
  danger: { color: C.error, fontSize: 16 },
  hint: { color: C.textSecondary, fontSize: 13 },
});

