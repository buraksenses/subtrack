import {useState} from "react";
import {Alert,Text,TextInput,Pressable,StyleSheet} from "react-native";
import {SafeAreaView} from "react-native-safe-area-context";
import {useSubscriptions} from "../../context/SubscriptionContext";
export default function AuthScreen(){
 const {login}=useSubscriptions(); const [email,setEmail]=useState("");const [password,setPassword]=useState("");const [register,setRegister]=useState(false);const [busy,setBusy]=useState(false);
 const submit=async()=>{if(busy)return;setBusy(true);try{await login(email.trim(),password,register);}catch(e){Alert.alert("İşlem başarısız",String(e));}finally{setBusy(false);}};
 return <SafeAreaView style={s.container}><Text style={s.title}>SubTrack</Text><Text style={s.text}>{register?"Hesap oluştur":"Giriş yap"}</Text>
 <TextInput style={s.input} placeholder="E-posta" placeholderTextColor="#94A3B8" autoCapitalize="none" keyboardType="email-address" value={email} onChangeText={setEmail}/>
 <TextInput style={s.input} placeholder="Şifre" placeholderTextColor="#94A3B8" secureTextEntry value={password} onChangeText={setPassword}/>
 <Pressable style={s.button} disabled={busy} onPress={submit}><Text style={s.text}>{busy?"Bekleyin...":register?"Kayıt ol":"Giriş yap"}</Text></Pressable>
 <Pressable disabled={busy} onPress={()=>setRegister(!register)}><Text style={s.text}>{register?"Zaten hesabım var":"Yeni hesap oluştur"}</Text></Pressable></SafeAreaView>;
}
const s=StyleSheet.create({container:{flex:1,justifyContent:"center",padding:24,gap:16,backgroundColor:"#0F172A"},title:{fontSize:36,fontWeight:"bold",color:"white"},text:{color:"white",fontSize:16},input:{backgroundColor:"#1E293B",color:"white",padding:16,borderRadius:12},button:{backgroundColor:"#6366F1",padding:16,borderRadius:12,alignItems:"center"}});
