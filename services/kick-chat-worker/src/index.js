// Deploy your own instance. OAuth codes and tokens transit only the fixed HTTPS exchange; never persist or log them.
const enc = new TextEncoder();
const json = (v,status=200) => Response.json(v,{status,headers:{"Cache-Control":"no-store"}});
let keyCache=null, keyExpires=0;
const bytes64 = s => Uint8Array.from(atob(s), c=>c.charCodeAt(0));
async function publicKey(force=false) {
  if(!force&&keyCache&&Date.now()<keyExpires)return keyCache;
  const r=await fetch("https://api.kick.com/public/v1/public-key",{redirect:"error"});
  if(!r.ok)throw Error("key unavailable");
  let raw=await r.text();
  if(raw.length>16384)throw Error("key response too large");
  if(raw.trim().startsWith("{")){const j=JSON.parse(raw);raw=j.data?.public_key??j.public_key??"";}
  if(typeof raw!=="string"||!raw.includes("-----BEGIN PUBLIC KEY-----"))throw Error("invalid key");
  const der=bytes64(raw.replace(/-----BEGIN PUBLIC KEY-----|-----END PUBLIC KEY-----|\s/g,""));
  keyCache=await crypto.subtle.importKey("spki",der,{name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},false,["verify"]);
  keyExpires=Date.now()+3600000;return keyCache;
}
async function verified(request,body){
  const id=request.headers.get("Kick-Event-Message-Id")||"";
  const stamp=request.headers.get("Kick-Event-Message-Timestamp")||"";
  const signature=request.headers.get("Kick-Event-Signature")||"";
  if(!/^[A-Za-z0-9_-]{1,128}$/.test(id)||stamp.length>64||signature.length>2048||
    !Number.isFinite(Date.parse(stamp))||Math.abs(Date.now()-Date.parse(stamp))>10*60000)return false;
  const sig=bytes64(signature),prefix=enc.encode(id+"."+stamp+".");
  const data=new Uint8Array(prefix.length+body.length);data.set(prefix);data.set(body,prefix.length);
  let ok=await crypto.subtle.verify("RSASSA-PKCS1-v1_5",await publicKey(),sig,data);
  // Refresh a rotated key at most once per minute, not for every invalid signature.
  if(!ok&&keyExpires-Date.now()<3540000)ok=await crypto.subtle.verify("RSASSA-PKCS1-v1_5",await publicKey(true),sig,data);
  return ok;
}
async function readBounded(request,max){
  const reader=request.body?.getReader();if(!reader)throw Error("empty");
  const chunks=[];let total=0;
  try{while(true){const {done,value}=await reader.read();if(done)break;total+=value.length;
    if(total>max)throw Error("oversized");chunks.push(value);}}
  finally{await reader.cancel().catch(()=>{});reader.releaseLock();}
  const out=new Uint8Array(total);let offset=0;for(const chunk of chunks){out.set(chunk,offset);offset+=chunk.length;}return out;
}
const permitted=(env,id)=>/^[1-9][0-9]{0,18}$/.test(id)&&String(env.ALLOWED_CHANNELS||"").split(",").map(x=>x.trim()).includes(id);
async function readerAuthorized(request,env){
  const secret=env.CHAT_READER_TOKEN;
  if(typeof secret!=="string"||secret.length<32||secret.length>256)return false;
  const given=request.headers.get("Authorization")||"";
  if(given.length>300)return false;
  const a=new Uint8Array(await crypto.subtle.digest("SHA-256",enc.encode(given)));
  const b=new Uint8Array(await crypto.subtle.digest("SHA-256",enc.encode("Bearer "+secret)));
  let diff=0;for(let i=0;i<a.length;i++)diff|=a[i]^b[i];return diff===0;
}
function clean(v,n){return typeof v==="string"?v.replace(/[\x00-\x1f\x7f]/g,"").slice(0,n):"";}
async function exchange(request,env){
  const clientId=env.KICK_CLIENT_ID,secret=env.KICK_CLIENT_SECRET;
  if(typeof clientId!=="string"||!clientId||typeof secret!=="string"||!secret)return json({error:"oauth unavailable"},503);
  if(!(request.headers.get("Content-Type")||"").startsWith("application/x-www-form-urlencoded"))return json({error:"content type"},415);
  const body=await readBounded(request,16384);
  const fields=new URLSearchParams(new TextDecoder("utf-8",{fatal:true}).decode(body));
  const keys=["client_id","redirect_uri","code","code_verifier","grant_type"];
  if([...fields.keys()].length!==keys.length||keys.some(k=>fields.getAll(k).length!==1)||
    fields.get("client_id")!==clientId||fields.get("redirect_uri")!=="http://localhost:53682/"||
    fields.get("grant_type")!=="authorization_code"||!/^[-._~A-Za-z0-9]{43,128}$/.test(fields.get("code_verifier")||"")||
    !/^[!-~]{1,4096}$/.test(fields.get("code")||""))return json({error:"invalid grant"},400);
  fields.set("client_secret",secret);
  const response=await fetch("https://id.kick.com/oauth/token",{method:"POST",redirect:"error",
    headers:{"Content-Type":"application/x-www-form-urlencoded"},body:fields.toString()});
  if(!response.ok)return json({error:"token exchange rejected"},response.status===429?429:400);
  const result=JSON.parse(new TextDecoder().decode(await readBounded(response,65536)));
  if(typeof result.access_token!=="string"||!/^[!-~]{16,8192}$/.test(result.access_token))return json({error:"invalid token response"},502);
  // The desktop needs only the short-lived access token; discard refresh tokens.
  const seconds=Number(result.expires_in);
  return json({access_token:result.access_token,expires_in:Number.isSafeInteger(seconds)&&seconds>0?Math.min(seconds,86400):3600});
}
export default {
  async fetch(request,env){
    const url=new URL(request.url);
    try{
      if(request.method==="POST"&&url.pathname==="/oauth/token")return await exchange(request,env);
      if(request.method==="POST"&&url.pathname==="/webhook"){
        if(request.headers.get("Kick-Event-Type")!=="chat.message.sent"||request.headers.get("Kick-Event-Version")!=="1")return json({ok:true});
        const body=await readBounded(request,128*1024);
        if(!await verified(request,body))return json({error:"signature"},401);
        const event=JSON.parse(new TextDecoder("utf-8",{fatal:true}).decode(body));
        const channel=String(event.broadcaster?.user_id??"");
        if(!permitted(env,channel))return json({ok:true});
        const entry={id:clean(event.message_id,128),author:clean(event.sender?.username,100),text:clean(event.content,500),received:Date.now()};
        if(!entry.id||!entry.author||!entry.text)return json({ok:true});
        const stub=env.CHAT.get(env.CHAT.idFromName(channel));
        return await stub.fetch("https://internal/add",{method:"POST",body:JSON.stringify(entry)});
      }
      if(request.method==="GET"&&url.pathname==="/messages"){
        if(!await readerAuthorized(request,env))return json({error:"unauthorized"},401);
        const channel=url.searchParams.get("channel")||"";
        if(!permitted(env,channel))return json({error:"channel"},403);
        return await env.CHAT.get(env.CHAT.idFromName(channel)).fetch("https://internal/read");
      }
      return json({error:"not found"},404);
    }catch{return json({error:"request failed"},400);}
  }
};
export class ChatBuffer {
  constructor(state){this.state=state;}
  async fetch(request){
    const path=new URL(request.url).pathname;
    if(path==="/add"&&request.method==="POST"){
      const entry=await request.json();
      await this.state.storage.transaction(async txn=>{
        let rows=(await txn.get("rows")||[]).filter(x=>Date.now()-x.received<3600000);
        if(!rows.some(x=>x.id===entry.id))rows.push(entry);
        await txn.put("rows",rows.slice(-100));
      });
      await this.state.storage.setAlarm(Date.now()+3600000);
      return json({ok:true});
    }
    if(path==="/read"){
      const rows=(await this.state.storage.get("rows")||[]).filter(x=>Date.now()-x.received<3600000);
      return json({messages:rows});
    }
    return json({error:"not found"},404);
  }
  async alarm(){await this.state.storage.deleteAll();}
}
