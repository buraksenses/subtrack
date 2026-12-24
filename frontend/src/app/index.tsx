import { useState } from "react";
import { BrandColors } from "@/constants/theme";
import {
  Alert,
  FlatList,
  Pressable,
  StyleSheet,
  Text,
  View,
} from "react-native";

import { useRouter } from "expo-router";
import { SafeAreaView } from "react-native-safe-area-context";

import { SessionEndedError } from "../services/sessionClient";
import SubscriptionCard from "../components/subtrack/SubscriptionCard";
import { useSubscriptions } from "../context/SubscriptionContext";

export default function HomeScreen() {
  const router = useRouter();

  const { subscriptions, removeSubscription, reload } =
    useSubscriptions();

  const [refreshing, setRefreshing] = useState(false);
  const refresh = async () => { setRefreshing(true); try { await reload(); } catch(e) { if (!(e instanceof SessionEndedError)) Alert.alert("Hata", String(e)); } finally { setRefreshing(false); } };
  const monthlyTotal = subscriptions.reduce((total, item) => {
    return (
      total + (item.billingCycle === "monthly" ? item.amount : item.amount / 12)
    );
  }, 0);

  return (
    <SafeAreaView style={styles.container}>
      <View style={styles.header}>
        <View style={{flex:1}}><Text style={styles.title}>Subviora</Text><Text style={styles.subtitle}>Aboneliklerin tek yerde.</Text></View>
        <Pressable accessibilityRole="button" accessibilityLabel="Ayarlar" style={styles.settings} onPress={()=>router.push("/settings")}><Text style={styles.settingsText}>⚙</Text></Pressable>
      </View>

      <View style={styles.summaryCard}>
        <Text style={styles.label}>Ortalama aylık harcama</Text>

        <Text style={styles.total}>₺{monthlyTotal.toFixed(2)}</Text>

        <Text style={styles.label}>{subscriptions.length} aktif abonelik</Text>
      </View>

      <Text style={styles.sectionTitle}>Aboneliklerim</Text>

      <FlatList
        data={subscriptions}
        refreshing={refreshing}
        onRefresh={refresh}
        keyExtractor={(item) => item.id}
        renderItem={({ item }) => (
          <SubscriptionCard subscription={item} onDelete={removeSubscription} />
        )}
        ListEmptyComponent={
          <View style={styles.empty}><Text style={styles.sectionTitle}>Henüz aboneliğin yok</Text><Text style={styles.emptyText}>İlk aboneliğini ekleyerek harcamalarını takip etmeye başla.</Text></View>
        }
        contentContainerStyle={{
          paddingBottom: 16,
        }}
        style={{ flex: 1 }}
      />

      <Pressable
        style={styles.button}
        accessibilityRole="button"
        onPress={() => router.push("/add-subscription")}
      >
        <Text style={styles.buttonText}>+ Abonelik Ekle</Text>
      </Pressable>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  container: {
    flex: 1,
    padding: 24,
    backgroundColor: BrandColors.background,
  },
  title: {
    fontSize: 32,
    fontWeight: "bold",
    color: BrandColors.white,
  },
  header: {flexDirection:"row",alignItems:"center",gap:16},
  settings:{width:48,height:48,borderRadius:16,backgroundColor:BrandColors.surface,alignItems:"center",justifyContent:"center"},
  settingsText:{color:BrandColors.text,fontSize:25},
  empty:{padding:24,backgroundColor:BrandColors.surface,borderRadius:20,alignItems:"center"},
  eyebrow: { color: BrandColors.secondary, fontSize: 11, fontWeight: "700", letterSpacing: 1.5, marginTop: 4 },
  subtitle: {
    color: BrandColors.textSecondary,
    marginTop: 8,
  },
  summaryCard: {
    backgroundColor: BrandColors.primary,
    padding: 24,
    borderRadius: 20,
    marginVertical: 24,
  },
  label: {
    color: BrandColors.primaryText,
    fontSize: 14,
  },
  total: {
    color: BrandColors.white,
    fontSize: 36,
    fontWeight: "bold",
    marginVertical: 12,
  },
  sectionTitle: {
    color: BrandColors.white,
    fontSize: 20,
    fontWeight: "600",
    marginBottom: 16,
  },
  emptyText: {
    color: BrandColors.textSecondary,
    textAlign: "center",
    marginTop: 0,
  },
  button: {
    backgroundColor: BrandColors.primary,
    padding: 16,
    borderRadius: 12,
    alignItems: "center",
  },
  buttonText: {
    color: BrandColors.white,
    fontWeight: "600",
    fontSize: 16,
  },
});
