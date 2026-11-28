import { createContext, useContext, useState, ReactNode, useRef } from "react";
import { Alert } from "react-native";
import { api } from "../services/api";
import { CreateSubscription, Subscription } from "../models/Subscription";
type Tokens = { accessToken: string; refreshToken: string; expiresIn: number };
interface State {
  signedIn: boolean; subscriptions: Subscription[];
  login: (email:string,password:string,register:boolean)=>Promise<void>;
  logout: ()=>void; deleteAccount: ()=>Promise<void>;
  reload: ()=>Promise<void>;
  addSubscription: (data:CreateSubscription)=>Promise<void>;
  removeSubscription: (id:string)=>Promise<void>;
}
const Context = createContext<State | undefined>(undefined);
export function SubscriptionProvider({children}:{children:ReactNode}) {
  const [signedIn,setSignedIn] = useState(false);
  const [subscriptions,setSubscriptions] = useState<Subscription[]>([]);
  const session = useRef<{tokens:Tokens; expires:number} | null>(null);
  const refreshing = useRef<Promise<string> | null>(null);
  const logout = () => { session.current=null; refreshing.current=null; setSignedIn(false); setSubscriptions([]); };
  const token = async ():Promise<string> => {
    const current=session.current;
    if (!current) throw new Error("Please sign in");
    if (Date.now()<current.expires-30000) return current.tokens.accessToken;
    if (!refreshing.current) {
      refreshing.current=api<Tokens>("/auth/refresh","POST",{refreshToken:current.tokens.refreshToken}).then(tokens=>{
        if(session.current!==current) throw new Error("Session changed");
        session.current={tokens,expires:Date.now()+tokens.expiresIn*1000}; return tokens.accessToken;
      }).catch(e=>{if(session.current===current) logout(); throw e;}).finally(()=>{refreshing.current=null;});
    }
    return refreshing.current;
  };
  const reload=async()=>{const current=session.current; const access=await token(); const rows=await api<Subscription[]>("/subscriptions","GET",undefined,access); if(session.current && (session.current===current || session.current.tokens.accessToken===access)) setSubscriptions(rows);};
  const login=async(email:string,password:string,register:boolean)=>{
    if(register) await api("/auth/register","POST",{email,password});
    const tokens=await api<Tokens>("/auth/login","POST",{email,password});
    const rows=await api<Subscription[]>("/subscriptions","GET",undefined,tokens.accessToken);
    session.current={tokens,expires:Date.now()+tokens.expiresIn*1000}; setSubscriptions(rows); setSignedIn(true);
  };
  const addSubscription=async(data:CreateSubscription)=>{
    await api("/subscriptions","POST",data,await token()); await reload();
  };
  const removeSubscription=async(id:string)=>{
    try {await api("/subscriptions/"+id,"DELETE",undefined,await token()); await reload();}
    catch(e){Alert.alert("Hata",String(e));}
  };
  const deleteAccount=async()=>{await api("/account","DELETE",undefined,await token()); logout();};
  return <Context.Provider value={{signedIn,subscriptions,login,logout,deleteAccount,reload,addSubscription,removeSubscription}}>{children}</Context.Provider>;
}
export function useSubscriptions(){const state=useContext(Context);if(!state)throw new Error("Missing provider");return state;}
