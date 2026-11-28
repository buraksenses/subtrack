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
      <View style={styles.info}>
        <Text style={styles.name}>{subscription.name}</Text>

        <Text style={styles.description}>
          {subscription.billingCycle === "monthly" ? "Aylık" : "Yıllık"}
          {" · "}
          {subscription.nextPaymentDate}
        </Text>
      </View>

      <Text style={styles.amount}>₺{subscription.amount.toFixed(2)}</Text>

      <Pressable onPress={handleDelete} style={styles.deleteButton}>
        <Text style={styles.deleteText}>Sil</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  card: {
    backgroundColor: "#1E293B",
    padding: 16,
    borderRadius: 12,
    flexDirection: "row",
    alignItems: "center",
    marginBottom: 12,
    gap: 12,
  },
  info: {
    flex: 1,
  },
  name: {
    color: "#FFFFFF",
    fontSize: 17,
    fontWeight: "600",
  },
  description: {
    color: "#94A3B8",
    fontSize: 12,
    marginTop: 6,
  },
  amount: {
    color: "#FFFFFF",
    fontSize: 15,
    fontWeight: "600",
  },
  deleteButton: {
    padding: 8,
  },
  deleteText: {
    color: "#F87171",
  },
});
