import { BrandColors } from "@/constants/theme";
import { Alert, Pressable, StyleSheet, Text, View } from "react-native";

import { Subscription } from "../../models/Subscription";

interface Props {
  subscription: Subscription;
  onDelete: (id: string) => void;
}

export default function SubscriptionCard({ subscription, onDelete }: Props) {
  const handleDelete = () => {
    Alert.alert("Aboneliği Sil", `${subscription.name} silinsin mi?`, [
      {
        text: "Vazgeç",
        style: "cancel",
      },
      {
        text: "Sil",
        style: "destructive",
        onPress: () => onDelete(subscription.id),
      },
    ]);
  };

  return (
    <View style={styles.card}>
      <View style={styles.avatar}><Text style={styles.avatarText}>{subscription.name.trim().slice(0, 1).toLocaleUpperCase("tr-TR")}</Text></View>
      <View style={styles.info}>
        <Text style={styles.name}>{subscription.name}</Text>

        <Text style={styles.description}>
          {subscription.billingCycle === "monthly" ? "Aylık" : "Yıllık"}
          {" · "}
          {subscription.nextPaymentDate}
        </Text>
      </View>

      <Text style={styles.amount}>₺{subscription.amount.toFixed(2)}</Text>

      <Pressable accessibilityRole="button" accessibilityLabel={subscription.name+" aboneliğini sil"} onPress={handleDelete} style={styles.deleteButton}>
        <Text style={styles.deleteText}>Sil</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  card: {
    backgroundColor: BrandColors.surface,
    padding: 16,
    borderRadius: 12,
    flexDirection: "row",
    alignItems: "center",
    marginBottom: 12,
    borderWidth: 1,
    borderColor: BrandColors.border,
    gap: 12,
  },
  avatar: { width: 40, height: 40, borderRadius: 12, backgroundColor: BrandColors.primary, alignItems: "center", justifyContent: "center" },
  avatarText: { color: BrandColors.white, fontSize: 18, fontWeight: "700" },
  info: {
    flex: 1,
  },
  name: {
    color: BrandColors.white,
    fontSize: 17,
    fontWeight: "600",
  },
  description: {
    color: BrandColors.textSecondary,
    fontSize: 12,
    marginTop: 6,
  },
  amount: {
    color: BrandColors.white,
    fontSize: 15,
    fontWeight: "600",
  },
  deleteButton: {
    minWidth: 44, minHeight: 44, justifyContent:"center", alignItems:"center",
  },
  deleteText: {
    color: BrandColors.error,
  },
});
