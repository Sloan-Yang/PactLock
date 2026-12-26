package org.pactlock;

import android.app.*;
import android.app.admin.DevicePolicyManager;
import android.content.*;
import android.content.pm.*;
import android.os.Build;
import android.provider.Settings;
import android.util.Base64;
import org.json.*;
import java.io.*;
import java.math.BigInteger;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.spec.*;
import java.util.*;

// Only local, user-selected launcher apps. Neither the app list nor package
// identifiers enter the shared device mailbox. Records survive target removal.
final class LocalLocks {
    private final Context context;
    private final SharedPreferences prefs;
    private final PackageManager pm;
    LocalLocks(Context app) {
        context=app.getApplicationContext();
        prefs=context.getSharedPreferences("PactLocal1",Context.MODE_PRIVATE);
        pm=context.getPackageManager();
    }
    static boolean usage(Context c) {
        AppOpsManager ops=c.getSystemService(AppOpsManager.class);
        int status=Build.VERSION.SDK_INT>=29?
            ops.unsafeCheckOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS,android.os.Process.myUid(),c.getPackageName()):
            ops.checkOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS,android.os.Process.myUid(),c.getPackageName());
        return status==AppOpsManager.MODE_ALLOWED;
    }
    static boolean permitted(Context c){return usage(c)&&Settings.canDrawOverlays(c);}
    private static byte[] utf8(String s){return s.getBytes(StandardCharsets.UTF_8);}
    private static String hex(byte[] bytes) {
        StringBuilder out=new StringBuilder();
        for(byte b:bytes)out.append(String.format(Locale.ROOT,"%02x",b&255));
        return out.toString();
    }
    private static String digest(byte[] bytes)throws Exception{return hex(MessageDigest.getInstance("SHA-256").digest(bytes));}
    private static void require(boolean ok,String error)throws IOException{if(!ok)throw new IOException(error);}
    private static Intent launchers(){return new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER);}
    private boolean safe(ApplicationInfo app) {
        if(app==null||app.uid<10000||!app.enabled||(app.flags&(ApplicationInfo.FLAG_SYSTEM|ApplicationInfo.FLAG_UPDATED_SYSTEM_APP))!=0||
           app.uid==android.os.Process.myUid()||app.packageName.equals(context.getPackageName()))return false;
        String pkg=app.packageName;
        Intent home=new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME).setPackage(pkg);
        if(!pm.queryIntentActivities(home,0).isEmpty()||pm.queryIntentActivities(launchers().setPackage(pkg),0).isEmpty())return false;
        DevicePolicyManager admins=context.getSystemService(DevicePolicyManager.class);
        if(admins!=null&&admins.getActiveAdmins()!=null)
            for(ComponentName name:admins.getActiveAdmins())if(pkg.equals(name.getPackageName()))return false;
        android.telecom.TelecomManager telecom=context.getSystemService(android.telecom.TelecomManager.class);
        if(telecom!=null&&pkg.equals(telecom.getDefaultDialerPackage()))return false;
        if(pkg.equals(android.provider.Telephony.Sms.getDefaultSmsPackage(context)))return false;
        String keyboard=Settings.Secure.getString(context.getContentResolver(),Settings.Secure.DEFAULT_INPUT_METHOD);
        if(keyboard!=null&&keyboard.startsWith(pkg+"/"))return false;
        return true;
    }
    private static String display(CharSequence original){
        String name=original.toString().replaceAll("[\\p{Cc}\\p{Cf}/\\\\]","").trim();
        int n=name.codePointCount(0,name.length());
        return n>60?name.substring(0,name.offsetByCodePoints(0,60)):name;
    }
    JSONArray applications()throws Exception {
        Map<String,JSONObject> map=new TreeMap<>();
        for(ResolveInfo choice:pm.queryIntentActivities(launchers(),0)){
            ApplicationInfo app=choice.activityInfo.applicationInfo;
            if(map.containsKey(app.packageName)||!safe(app))continue;
            String label=display(pm.getApplicationLabel(app));
            if(!label.isEmpty())map.put(app.packageName,new JSONObject().put("pkg",app.packageName).put("name",label));
        }
        return new JSONArray(map.values());
    }
    private PackageInfo installed(String pkg)throws Exception {
        PackageInfo info=pm.getPackageInfo(pkg,PackageManager.GET_SIGNING_CERTIFICATES);
        require(safe(info.applicationInfo)&&info.signingInfo!=null,"请选择可启动的第三方应用，系统应用和关键组件不可锁定。");
        return info;
    }
    private String signers(PackageInfo info)throws Exception{
        // Use the oldest verified signing identity to allow Android key rotation.
        SigningInfo signing=info.signingInfo;
        if(!signing.hasMultipleSigners()){
            android.content.pm.Signature[] history=signing.getSigningCertificateHistory();
            require(history!=null&&history.length>0,"无法确认应用的签名。");
            return digest(history[0].toByteArray());
        }
        List<String> ids=new ArrayList<>();
        for(android.content.pm.Signature cert:signing.getApkContentsSigners())ids.add(digest(cert.toByteArray()));
        require(!ids.isEmpty(),"无法确认签名集合。");
        Collections.sort(ids);
        return String.join(".",ids);
    }
    boolean matches(JSONObject record){
        try{return record.getString("cert").equals(signers(installed(record.getString("pkg"))));}
        catch(Exception e){return false;}
    }
    private static String binding(String pkg,String cert)throws Exception {
        return digest(utf8("PactLock/android/v1/"+pkg+"/"+cert)).substring(0,24);
    }
    private JSONObject get(String id)throws Exception {
        require(id!=null&&id.matches("[0-9a-f]{56}"),"委托编号无效。");
        String value=prefs.getString(id,null);
        require(value!=null,"委托已结束，请刷新。");
        JSONObject r=new JSONObject(value);
        require(id.equals(r.getString("id"))&&id.substring(32).equals(binding(r.getString("pkg"),r.getString("cert"))),"委托应用已变化。");
        return r;
    }
    private JSONObject save(JSONObject r)throws Exception {
        require(prefs.edit().putString(r.getString("id"),r.toString()).commit(),"无法保存本机委托。");
        return r;
    }
    synchronized JSONObject create(String pkg)throws Exception{
        PackageInfo app=installed(pkg);
        require(prefs.getAll().size()<64,"本机委托数量已达上限。");
        for(String key:prefs.getAll().keySet()){
            JSONObject r=get(key);
            require(!pkg.equals(r.getString("pkg"))||"done".equals(r.getString("stage")),"已为这个应用创建委托。");
        }
        String cert=signers(app);
        String id=UUID.randomUUID().toString().replace("-","")+binding(pkg,cert);
        String label="Android · "+display(pm.getApplicationLabel(app.applicationInfo));
        return save(new JSONObject().put("pkg",pkg).put("label",label).put("cert",cert)
            .put("id",id).put("name",Base64.encodeToString(utf8(label),Base64.NO_WRAP)).put("stage","draft"));
    }
    // Pact1 transports CNG P-256 points and fixed-width r||s. Android's
    // standard Signature implementation takes the same point and a DER pair.
    private static byte[] decode(String s,int expected)throws Exception {
        byte[] data=Base64.decode(s,Base64.NO_WRAP);
        require(data.length==expected&&Base64.encodeToString(data,Base64.NO_WRAP).equals(s),"签名编码无效。");
        return data;
    }
    static boolean verify(String id,String name,String pub,String raw,boolean release)throws Exception{
        if(raw==null||raw.length()>1024)return false;
        String[] fields=raw.split("\\|",-1);
        if(fields.length!=(release?3:4)||!(release?"Pact1-release":"Pact1-paired").equals(fields[0])||
            !id.equals(fields[1])||(!release&&!pub.equals(fields[2])))return false;
        byte[] key=decode(pub,72);
        if(!Arrays.equals(Arrays.copyOf(key,8),new byte[]{69,67,83,49,32,0,0,0}))return false;
        AlgorithmParameters parameters=AlgorithmParameters.getInstance("EC");
        parameters.init(new ECGenParameterSpec("secp256r1"));
        ECPoint point=new ECPoint(new BigInteger(1,Arrays.copyOfRange(key,8,40)),new BigInteger(1,Arrays.copyOfRange(key,40,72)));
        PublicKey publicKey=KeyFactory.getInstance("EC").generatePublic(new ECPublicKeySpec(point,parameters.getParameterSpec(ECParameterSpec.class)));
        byte[] signature=decode(fields[fields.length-1],64);
        byte[] x=new BigInteger(1,Arrays.copyOfRange(signature,0,32)).toByteArray();
        byte[] y=new BigInteger(1,Arrays.copyOfRange(signature,32,64)).toByteArray();
        ByteArrayOutputStream der=new ByteArrayOutputStream();
        der.write(48);der.write(4+x.length+y.length);der.write(2);der.write(x.length);der.write(x);
        der.write(2);der.write(y.length);der.write(y);
        java.security.Signature verifier=java.security.Signature.getInstance("SHA256withECDSA");
        verifier.initVerify(publicKey);
        verifier.update(utf8("PactLock/v1/"+(release?"release":"receipt")+"/"+id+"|"+name+"|"+pub));
        return verifier.verify(der.toByteArray());
    }
    private void validate(JSONObject r,boolean permit)throws Exception{
        require(verify(r.getString("id"),r.getString("name"),r.getString("pub"),
            r.getString(permit?"release":"receipt"),permit),"签名不属于本次委托。");
    }
    synchronized void receive(String id,String raw)throws Exception{
        JSONObject r=get(id);
        if("draft".equals(r.getString("stage"))){
            require(raw!=null&&raw.length()<1024&&raw.split("\\|",-1).length==4,"保管回执无效。");
            r.put("pub",raw.split("\\|",-1)[2]).put("receipt",raw);
            validate(r,false);
            save(r.put("stage","ready"));
        }else{
            require("locked".equals(r.getString("stage")),"委托状态已改变。");
            r.put("release",raw);
            validate(r,true);
            save(r.put("stage","permitted"));
        }
    }
    synchronized JSONObject review(String id,boolean release)throws Exception{
        JSONObject r=get(id);
        require((release?"permitted":"ready").equals(r.getString("stage")),"尚未收到有效授权。");
        validate(r,false);
        if(release)validate(r,true);
        else {
            require(matches(r),"程序不存在或签名已更改，请重新选择。");
            require(permitted(context),"请先允许使用情况访问和在其他应用上层显示。");
        }
        return r;
    }
    synchronized void complete(String id,boolean release)throws Exception{
        JSONObject r=review(id,release);
        save(r.put("stage",release?"done":"locked"));
        LocalGuard.refresh(context);
    }
    synchronized void retire(String id)throws Exception{
        require("done".equals(get(id).getString("stage")),"委托尚未结束。");
        drop(id);
    }
    synchronized void drop(String id)throws Exception{
        String stage=get(id).getString("stage");
        require(stage.equals("draft")||stage.equals("ready")||stage.equals("done"),"已锁定，需原保管人授权。");
        require(prefs.edit().remove(id).commit(),"无法清理委托。");
    }
    synchronized Map<String,JSONObject> locked(){
        Map<String,JSONObject> result=new HashMap<>();
        for(String key:prefs.getAll().keySet())try{
            JSONObject row=get(key);
            String state=row.getString("stage");
            if(state.equals("locked")||state.equals("permitted")){
                validate(row,false);
                result.put(row.getString("pkg"),row);
            }
        }catch(Exception ignored){/* An unreadable record must not activate an unrelated package. */}
        return result;
    }
    synchronized JSONObject overview()throws Exception{
        JSONArray rows=new JSONArray();
        for(String id:prefs.getAll().keySet()){
            JSONObject row=get(id);
            rows.put(row.put("present",matches(row)));
        }
        return new JSONObject().put("rows",rows).put("usage",usage(context))
          .put("overlay",Settings.canDrawOverlays(context)).put("running",LocalGuard.running);
    }
}
