import { useCallback, useEffect, useRef, useState } from "react";
import { ActivityIndicator, Alert, FlatList, Pressable, StyleSheet, Text, View } from "react-native";
import { BrandColors as C } from "@/constants/theme";
import { useSubscriptions } from "../context/SubscriptionContext";
import type { ActiveSession } from "../models/ActiveSession";
import { ApiError, SessionEndedError } from "../services/sessionClient";

function dateLabel(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "Bilinmiyor" : date.toLocaleString("tr-TR");
}

export default function SessionsScreen() {
  const { listSessions, revokeSession } = useSubscriptions();
  const [sessions, setSessions] = useState<ActiveSession[]>([]);
  const [loading, setLoading] = useState(true);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const pending = useRef(false);

  const load = useCallback(async () => {
    if (pending.current) return;
    pending.current = true;
    setLoading(true);
    setError(null);
    try {
      setSessions(await listSessions());
    } catch (e) {
      if (!(e instanceof SessionEndedError)) setError("Oturumlar yüklenemedi. Tekrar deneyin.");
    } finally {
      setLoading(false);
      pending.current = false;
    }
  }, [listSessions]);

  useEffect(() => {
    void Promise.resolve().then(load);
  }, [load]);

  const confirmRevoke = (session: ActiveSession) => {
    if (session.isCurrent || pending.current) return;
    Alert.alert("Oturumu kapat", "Bu oturumdaki cihaz yeniden giriş yapmak zorunda kalacak.", [
      { text: "Vazgeç", style: "cancel" },
      { text: "Oturumu kapat", style: "destructive", onPress: async () => {
        if (pending.current) return;
        pending.current = true;
        setBusyId(session.id);
        setError(null);
        try {
          await revokeSession(session.id);
          setSessions(rows => rows.filter(row => row.id !== session.id));
        } catch (e) {
          if (e instanceof SessionEndedError) return;
          if (!(e instanceof ApiError && e.status === 404)) {
            setError("Oturum kapatılamadı veya işlem doğrulanamadı. Listeyi yenileyip kontrol edin.");
            return;
          }
        } finally {
          pending.current = false;
          setBusyId(null);
        }
        await load();
      } },
    ]);
  };

  const ordered = [...sessions].sort((a, b) => Number(b.isCurrent) - Number(a.isCurrent)
    || Date.parse(b.createdAt) - Date.parse(a.createdAt));

  return (
    <FlatList
      contentContainerStyle={s.container}
      data={ordered}
      keyExtractor={item => item.id}
      refreshing={loading}
      onRefresh={() => void load()}
      ListHeaderComponent={
        <View style={s.header}>
          <Text style={s.heading}>Cihazlar ve oturumlar</Text>
          <Text style={s.hint}>Son yenileme zamanı, son API isteğinin kesin zamanı değildir.</Text>
          {error && <View style={s.errorBox}>
            <Text accessibilityRole="alert" style={s.error}>{error}</Text>
            <Pressable accessibilityRole="button" disabled={loading || busyId !== null} onPress={() => void load()}>
              <Text style={s.retry}>Tekrar dene</Text>
            </Pressable>
          </View>}
        </View>
      }
      ListEmptyComponent={loading ? <ActivityIndicator color={C.primary} /> : !error ? <Text style={s.hint}>Aktif oturum bulunamadı.</Text> : undefined}
      renderItem={({ item }) => (
        <View style={s.card}>
          <View style={s.row}>
            <Text style={s.device}>{item.clientLabel || "Bilinmeyen cihaz"}</Text>
            {item.isCurrent && <Text style={s.current}>Bu oturum</Text>}
          </View>
          <Text style={s.hint}>Giriş: {dateLabel(item.createdAt)}</Text>
          <Text style={s.hint}>Son yenileme: {item.lastRenewedAt ? dateLabel(item.lastRenewedAt) : "Bilinmiyor"}</Text>
          <Text style={s.hint}>Sona erme: {dateLabel(item.expiresAt)}</Text>
          {!item.isCurrent && (
            <Pressable accessibilityRole="button" disabled={loading || busyId !== null} onPress={() => confirmRevoke(item)} style={s.revoke}>
              <Text style={[s.error, (loading || busyId !== null) && { opacity: 0.5 }]}>{busyId === item.id ? "Kapatılıyor..." : "Oturumu kapat"}</Text>
            </Pressable>
          )}
        </View>
      )}
    />
  );
}

const s = StyleSheet.create({
  container: { padding: 24, gap: 12, flexGrow: 1 },
  header: { gap: 10, marginBottom: 8 },
  heading: { color: C.text, fontWeight: "700", fontSize: 22 },
  hint: { color: C.textSecondary, fontSize: 13, lineHeight: 20 },
  card: { backgroundColor: C.surface, borderColor: C.border, borderWidth: 1, borderRadius: 16, padding: 16, gap: 6 },
  row: { flexDirection: "row", alignItems: "center", gap: 8, flexWrap: "wrap" },
  device: { flex: 1, color: C.text, fontSize: 17, fontWeight: "600" },
  current: { color: C.secondary, fontWeight: "600", fontSize: 12 },
  revoke: { minHeight: 44, justifyContent: "center", alignItems: "flex-start" },
  errorBox: { borderColor: C.border, borderWidth: 1, borderRadius: 12, padding: 12, gap: 8 },
  error: { color: C.error, fontSize: 14, fontWeight: "600" },
  retry: { color: C.secondary, fontSize: 15, fontWeight: "600", paddingVertical: 8 },
});
