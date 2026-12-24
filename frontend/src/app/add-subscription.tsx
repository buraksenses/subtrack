import DateField from "../components/subtrack/DateField";
import { BrandColors } from "@/constants/theme";
import { useState } from "react";

import {
  Alert,
  Keyboard,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
} from "react-native";

import { useRouter } from "expo-router";
import { useSubscriptions } from "../context/SubscriptionContext";
import { SessionEndedError } from "../services/sessionClient";
import { BillingCycle } from "../models/Subscription";

export default function AddSubscriptionScreen() {
  const router = useRouter();
  const { addSubscription } = useSubscriptions();

  const [name, setName] = useState("");
  const [amount, setAmount] = useState("");
  const [date, setDate] = useState("");

  const [billingCycle, setBillingCycle] = useState<BillingCycle>("monthly");

  const [saving,setSaving] = useState(false);
  const handleSave = async () => {
    if(saving)return;
    const parsedAmount = Number(amount.replace(",", "."));

    if (!name.trim() || !Number.isFinite(parsedAmount) || parsedAmount <= 0) {
      Alert.alert("Hata", "Geçerli bir abonelik adı ve tutar giriniz.");
      return;
    }

    const parsedDate = new Date(`${date}T00:00:00Z`);

    if (
      !/^\d{4}-\d{2}-\d{2}$/.test(date) ||
      Number.isNaN(parsedDate.getTime()) ||
      parsedDate.toISOString().slice(0, 10) !== date
    ) {
      Alert.alert("Hata", "Geçerli bir tarih giriniz (YYYY-MM-DD).");
      return;
    }

    Keyboard.dismiss();
    setSaving(true);
    try { await addSubscription({
      name: name.trim(),
      amount: parsedAmount,
      billingCycle,
      nextPaymentDate: date,
    });

    if (router.canGoBack()) router.back();
    } catch (e) {
      if (!(e instanceof SessionEndedError)) Alert.alert("Hata", String(e));
    } finally { setSaving(false); }
  };

  return (
    <ScrollView
      contentContainerStyle={styles.container}
      keyboardShouldPersistTaps="handled"
      keyboardDismissMode="on-drag"
      automaticallyAdjustKeyboardInsets
    >
      <Text style={styles.label}>Abonelik Adı</Text>

      <TextInput
        style={styles.input}
        value={name}
        onChangeText={setName}
        placeholder="Netflix"
        placeholderTextColor={BrandColors.textSecondary}
      />

      <Text style={styles.label}>Tutar (TL)</Text>

      <TextInput
        style={styles.input}
        value={amount}
        onChangeText={setAmount}
        keyboardType="decimal-pad"
        placeholder="299,99"
        placeholderTextColor={BrandColors.textSecondary}
      />

      <Text style={styles.label}>Ödeme Periyodu</Text>

      <View style={styles.options}>
        {(["monthly", "yearly"] as const).map((cycle) => (
          <Pressable
            key={cycle}
            accessibilityRole="button"
            accessibilityState={{selected:billingCycle===cycle}}
            disabled={saving}
            onPress={() => setBillingCycle(cycle)}
            style={[
              styles.option,
              billingCycle === cycle && styles.selectedOption,
            ]}
          >
            <Text style={styles.optionText}>
              {cycle === "monthly" ? "Aylık" : "Yıllık"}
            </Text>
          </Pressable>
        ))}
      </View>

      <Text style={styles.label}>Sonraki Ödeme Tarihi</Text>

      <DateField value={date} onChange={setDate} disabled={saving} />

      <Pressable style={[styles.button,saving&&{opacity:0.6}]} accessibilityRole="button" disabled={saving} onPress={handleSave}>
        <Text style={styles.buttonText}>{saving ? "Kaydediliyor..." : "Kaydet"}</Text>
      </Pressable>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {
    padding: 24,
    backgroundColor: BrandColors.background,
    flexGrow: 1,
  },
  label: {
    color: BrandColors.textSecondary,
    fontSize: 15,
    marginBottom: 8,
  },
  input: {
    backgroundColor: BrandColors.surface,
    color: BrandColors.white,
    padding: 16,
    borderRadius: 12,
    fontSize: 16,
    marginBottom: 24,
    borderWidth: 1,
    borderColor: BrandColors.border,
  },
  options: {
    flexDirection: "row",
    gap: 12,
    marginBottom: 24,
  },
  option: {
    flex: 1,
    backgroundColor: BrandColors.surface,
    padding: 16,
    borderRadius: 12,
    alignItems: "center",
  },
  selectedOption: {
    backgroundColor: BrandColors.primary,
  },
  optionText: {
    color: BrandColors.white,
  },
  button: {
    backgroundColor: BrandColors.primary,
    padding: 16,
    borderRadius: 12,
    alignItems: "center",
    marginTop: 12,
  },
  buttonText: {
    color: BrandColors.white,
    fontSize: 16,
    fontWeight: "600",
  },
});
