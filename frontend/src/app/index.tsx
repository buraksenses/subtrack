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

import SubscriptionCard from "../components/subtrack/SubscriptionCard";
import { useSubscriptions } from "../context/SubscriptionContext";

export default function HomeScreen() {
  const router = useRouter();

  const { subscriptions, removeSubscription, logout, deleteAccount, reload } =
    useSubscriptions();

  const monthlyTotal = subscriptions.reduce((total, item) => {
    return (
      total + (item.billingCycle === "monthly" ? item.amount : item.amount / 12)
    );
  }, 0);

  return (
    <SafeAreaView style={styles.container}>
      <Text style={styles.title}>Subviora</Text>
      <Text style={styles.eyebrow}>ABONELİK YÖNETİMİ</Text>
      <Pressable onPress={logout}>
        <Text style={styles.subtitle}>Çıkış yap</Text>
      </Pressable>
      <Pressable
        onPress={() =>
          Alert.alert("Hesabı sil", "Tüm veriler silinecek.", [
            { text: "Vazgeç", style: "cancel" },
            {
              text: "Sil",
              style: "destructive",
              onPress: () =>
                deleteAccount().catch((e) => Alert.alert("Hata", String(e))),
            },
          ])
        }
      >
        <Text style={styles.subtitle}>Hesabı sil</Text>
      </Pressable>
      <Pressable
        onPress={() => reload().catch((e) => Alert.alert("Hata", String(e)))}
      >
        <Text style={styles.subtitle}>Yenile</Text>
      </Pressable>

      <Text style={styles.subtitle}>Aboneliklerini kontrol altına al.</Text>

      <View style={styles.summaryCard}>
        <Text style={styles.label}>Ortalama aylık harcama</Text>

        <Text style={styles.total}>₺{monthlyTotal.toFixed(2)}</Text>

        <Text style={styles.label}>{subscriptions.length} aktif abonelik</Text>
      </View>

      <Text style={styles.sectionTitle}>Aboneliklerim</Text>

      <FlatList
        data={subscriptions}
        keyExtractor={(item) => item.id}
        renderItem={({ item }) => (
          <SubscriptionCard subscription={item} onDelete={removeSubscription} />
        )}
        ListEmptyComponent={
          <Text style={styles.emptyText}>Henüz aboneliğin bulunmuyor.</Text>
        }
        contentContainerStyle={{
          paddingBottom: 16,
        }}
        style={{ flex: 1 }}
      />

      <Pressable
        style={styles.button}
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
    marginTop: 32,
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
