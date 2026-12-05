import { useState } from "react";
import { Modal, Pressable, StyleSheet, Text, View, Keyboard } from "react-native";
import { BrandColors as C } from "@/constants/theme";

const months = ["Ocak","Şubat","Mart","Nisan","Mayıs","Haziran","Temmuz","Ağustos","Eylül","Ekim","Kasım","Aralık"];
const key = (y:number,m:number,d:number) => [y,String(m+1).padStart(2,"0"),String(d).padStart(2,"0")].join("-");
export default function DateField({value,onChange,disabled}:{value:string;onChange:(v:string)=>void;disabled?:boolean}) {
  const now = new Date();
  const [open,setOpen] = useState(false);
  const [month,setMonth] = useState(new Date(now.getFullYear(),now.getMonth(),1));
  const y=month.getFullYear(), m=month.getMonth();
  const offset=(new Date(y,m,1).getDay()+6)%7;
  const days=new Date(y,m+1,0).getDate();
  const move=(n:number)=>setMonth(new Date(y,m+n,1));
  return <>
    <Pressable accessibilityRole="button" accessibilityLabel="Ödeme tarihi seç" disabled={disabled} style={s.field} onPress={()=>{Keyboard.dismiss();setMonth(value?new Date(Number(value.slice(0,4)),Number(value.slice(5,7))-1,1):new Date(now.getFullYear(),now.getMonth(),1));setOpen(true);}}>
      <Text style={{color:value?C.text:C.textSecondary,fontSize:16}}>{value?value.split("-").reverse().join("."):"Tarih seç"}</Text><Text style={s.accent}>▦</Text>
    </Pressable>
    <Modal visible={open} transparent animationType="fade" onRequestClose={()=>setOpen(false)}>
      <View style={s.overlay}><View style={s.panel} accessibilityViewIsModal>
        <Text style={s.title}>Ödeme tarihi</Text>
        <View style={s.header}><Pressable accessibilityRole="button" accessibilityLabel="Önceki ay" style={s.nav} onPress={()=>move(-1)}><Text style={s.accent}>‹</Text></Pressable><Text style={s.title}>{months[m]} {y}</Text><Pressable accessibilityRole="button" accessibilityLabel="Sonraki ay" style={s.nav} onPress={()=>move(1)}><Text style={s.accent}>›</Text></Pressable></View>
        <View style={s.grid}>{["Pt","Sa","Ça","Pe","Cu","Ct","Pa"].map(d=><View key={d} style={s.cell}><Text style={s.muted}>{d}</Text></View>)}
        {Array.from({length:42},(_,i)=>{const d=i-offset+1;const valid=d>0&&d<=days;const date=key(y,m,d);return <View key={i} style={s.cell}>{valid&&<Pressable accessibilityRole="button" accessibilityLabel={d+" "+months[m]+" "+y} accessibilityState={{selected:date===value}} style={[s.day,date===value&&s.selected]} onPress={()=>{onChange(date);setOpen(false);}}><Text style={s.dayText}>{d}</Text></Pressable>}</View>})}</View>
        <Pressable accessibilityRole="button" style={s.nav} onPress={()=>setOpen(false)}><Text style={s.accent}>Vazgeç</Text></Pressable>
      </View></View>
    </Modal>
  </>;
}
const s=StyleSheet.create({
 field:{minHeight:56,backgroundColor:C.surface,borderColor:C.border,borderWidth:1,borderRadius:14,paddingHorizontal:16,flexDirection:"row",alignItems:"center",justifyContent:"space-between",marginBottom:24},
 overlay:{flex:1,backgroundColor:"rgba(0,0,0,0.65)",justifyContent:"center",padding:16},
 panel:{backgroundColor:C.surface,borderRadius:24,padding:16,width:"100%",maxWidth:420,alignSelf:"center",gap:12},
 title:{color:C.text,fontSize:17,fontWeight:"700"},header:{flexDirection:"row",alignItems:"center",justifyContent:"space-between"},
 nav:{minHeight:44,minWidth:44,alignItems:"center",justifyContent:"center"},accent:{color:C.secondary,fontSize:18,fontWeight:"600"},
 grid:{flexDirection:"row",flexWrap:"wrap"},cell:{width:"14.2857%",height:44,alignItems:"center",justifyContent:"center"},
 day:{width:"100%",height:44,alignItems:"center",justifyContent:"center",borderRadius:12},selected:{backgroundColor:C.primary},dayText:{color:C.text,fontSize:15},muted:{color:C.textSecondary,fontSize:12}
});
