import { useState } from "react";
import { Alert, Pressable, StyleSheet, Text, View, ScrollView } from "react-native";
import { BrandColors as C } from "@/constants/theme";
import { useSubscriptions } from "../context/SubscriptionContext";
export default function SettingsScreen(){
 const {logout,deleteAccount}=useSubscriptions();
 const [busy,setBusy]=useState(false);
 const remove=()=>Alert.alert("Hesabı sil","Hesabın ve tüm aboneliklerin kalıcı olarak silinecek.",[{text:"Vazgeç",style:"cancel"},{text:"Hesabı sil",style:"destructive",onPress:async()=>{setBusy(true);try{await deleteAccount();}catch(e){Alert.alert("Hata",String(e));}finally{setBusy(false);}}}]);
 return <ScrollView contentContainerStyle={s.container}><Text style={s.heading}>Hesap</Text><View style={s.card}><Pressable accessibilityRole="button" disabled={busy} style={s.row} onPress={()=>Alert.alert("Çıkış yap","Oturumunu kapatmak istiyor musun?",[{text:"Vazgeç",style:"cancel"},{text:"Çıkış yap",onPress:logout}])}><Text style={s.text}>Çıkış yap</Text><Text style={s.text}>›</Text></Pressable></View><Text style={s.heading}>Hesap yönetimi</Text><View style={s.card}><Pressable accessibilityRole="button" disabled={busy} style={s.row} onPress={remove}><Text style={s.danger}>{busy?"Siliniyor...":"Hesabı sil"}</Text><Text style={s.danger}>›</Text></Pressable></View><Text style={s.hint}>Hesap silme işlemi geri alınamaz.</Text></ScrollView>;
}
const s=StyleSheet.create({container:{padding:24,gap:12},heading:{color:C.textSecondary,fontSize:13,fontWeight:"600",marginTop:16},card:{backgroundColor:C.surface,borderRadius:16,borderWidth:1,borderColor:C.border},row:{minHeight:60,padding:16,flexDirection:"row",justifyContent:"space-between",alignItems:"center"},text:{color:C.text,fontSize:16},danger:{color:C.error,fontSize:16},hint:{color:C.textSecondary,fontSize:13}});
