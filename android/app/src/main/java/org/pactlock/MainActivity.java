package org.pactlock;
import android.app.*;
import android.content.*;
import android.net.Uri;
import android.provider.Settings;
import org.json.JSONObject;
import android.os.Bundle;
import android.view.*;
import android.webkit.*;
import android.widget.FrameLayout;
import android.widget.Toast;
import java.io.*;
import java.nio.charset.StandardCharsets;

public final class MainActivity extends Activity {
    // Keep the origin stable. Saved device bindings and keys belong to this origin.
    static final String HOME="https://pactlock.invalid/keeper.html";
    WebView web;
    LocalLocks local;
    private volatile boolean trusted,foreground;
    private boolean showLocal;
    @Override protected void onNewIntent(Intent intent){
        super.onNewIntent(intent);
        setIntent(intent);
        showLocal="org.pactlock.LOCAL".equals(intent.getAction());
        signalLocal();
    }
    private void signalLocal(){
        if(!trusted||!localPage())return;
        web.evaluateJavascript("window.dispatchEvent(new Event('"+(showLocal?"open-pact-local":"refresh-pact-local")+"'))",null);
        showLocal=false;
    }
    @Override protected void onPause(){foreground=false;super.onPause();}
    ValueCallback<Uri[]> picker;
    String pending;
    boolean pairedSave;
    PermissionRequest cameraRequest;
    static final String CHANNEL="requests";
    static final String CAMERA=android.Manifest.permission.CAMERA;
    static final String NOTICES=android.Manifest.permission.POST_NOTIFICATIONS;
    private boolean localPage(){return web!=null&&HOME.equals(web.getUrl())&&!isFinishing()&&!isDestroyed();}
    private boolean permitted(String permission){
        return checkSelfPermission(permission)==android.content.pm.PackageManager.PERMISSION_GRANTED;
    }
    private void completeCamera(){
        PermissionRequest p=cameraRequest;cameraRequest=null;
        if(p==null)return;
        if(localPage()&&permitted(CAMERA))p.grant(new String[]{PermissionRequest.RESOURCE_VIDEO_CAPTURE});
        else p.deny();
    }
    @Override public void onRequestPermissionsResult(int requestCode,String[] permissions,int[] grants){
        super.onRequestPermissionsResult(requestCode,permissions,grants);
        if(requestCode==3)completeCamera();
        if(requestCode==4)toast(permitted(NOTICES)?"已开启通知":"未开启系统通知，仍可在应用中查看申请。");
    }
    @Override protected void onResume(){
        super.onResume();
        foreground=true;
        if(local!=null&&!LocalGuard.running&&LocalLocks.permitted(this))LocalGuard.refresh(this);
        signalLocal();
        if(localPage())web.evaluateJavascript("window.dispatchEvent(new Event('online'))",null);
    }
    void toast(String message){ Toast.makeText(this,message,Toast.LENGTH_LONG).show(); }
    @Override public void onCreate(Bundle b){
        super.onCreate(b);
        local=new LocalLocks(this);
        showLocal="org.pactlock.LOCAL".equals(getIntent().getAction());
        // WebView draws through padding when targeting Android 15. Give the
        // system bars and cutout their own space outside its viewport.
        FrameLayout frame=new FrameLayout(this);
        frame.setBackgroundColor(android.graphics.Color.WHITE);
        web=new WebView(this);
        frame.addView(web,new FrameLayout.LayoutParams(-1,-1));
        setContentView(frame);
        if(android.os.Build.VERSION.SDK_INT>=30){
            getWindow().setDecorFitsSystemWindows(false);
            frame.setOnApplyWindowInsetsListener((v,i)->{
                android.graphics.Insets bars=i.getInsets(WindowInsets.Type.systemBars()|
                    WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
                v.setPadding(bars.left,bars.top,bars.right,bars.bottom);
                return WindowInsets.CONSUMED;
            });
            WindowInsetsController bars=getWindow().getInsetsController();
            int light=WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS|
                WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
            if(bars!=null)bars.setSystemBarsAppearance(light,light);
            frame.requestApplyInsets();
        }else getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        WebSettings s=web.getSettings(); s.setJavaScriptEnabled(true);
        s.setAllowFileAccess(false); s.setAllowContentAccess(false); s.setDomStorageEnabled(true);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        s.setGeolocationEnabled(false);
        NotificationManager nm=getSystemService(NotificationManager.class);
        nm.createNotificationChannel(new NotificationChannel(CHANNEL,"好友申请与回复",NotificationManager.IMPORTANCE_DEFAULT));
        web.setWebViewClient(new WebViewClient(){
            @Override public void onPageStarted(WebView view,String address,android.graphics.Bitmap favicon){
                trusted=HOME.equals(address)&&view==web;
            }
            @Override public void onPageFinished(WebView view,String address){
                trusted=HOME.equals(address)&&view==web;
                signalLocal();
            }
            @Override public boolean shouldOverrideUrlLoading(WebView w,WebResourceRequest r){return true;}
            @Override public WebResourceResponse shouldInterceptRequest(WebView w,WebResourceRequest r){
                if(r.isForMainFrame() && HOME.equals(r.getUrl().toString())){
                    try{return new WebResourceResponse("text/html","UTF-8",getAssets().open("keeper.html"));}
                    catch(IOException ignored){}
                }
                // Only signed commands, their preflights and a health probe.
                // WebSocket destinations are also restricted by the embedded CSP.
                String url=r.getUrl().toString();
                if(!r.isForMainFrame()&&r.getMethod().matches("GET|POST|OPTIONS")&&
                   (url.startsWith("https://api.sloan-yang.com/")||
                    ((getApplicationInfo().flags & android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE)!=0 &&
                     url.startsWith("http://127.0.0.1:18761/")))&&
                   url.substring(url.indexOf('/',8)).matches("/(healthz|v2/(register|invite|claim|cancel|confirm|unlink|sync|ticket|send))"))
                    return null;
                return new WebResourceResponse("text/plain","UTF-8",new ByteArrayInputStream(new byte[0]));
            }
        });
        web.setWebChromeClient(new WebChromeClient(){
            @Override public void onPermissionRequest(PermissionRequest p){
                String[] requested=p.getResources();
                Uri origin=p.getOrigin();
                if(!localPage()||cameraRequest!=null||origin==null||!"https".equals(origin.getScheme())||
                   !"pactlock.invalid".equals(origin.getHost())||(origin.getPort()!=-1&&origin.getPort()!=443)||
                   requested.length!=1||!PermissionRequest.RESOURCE_VIDEO_CAPTURE.equals(requested[0])){
                    p.deny();return;
                }
                cameraRequest=p;
                if(permitted(CAMERA))completeCamera();
                else requestPermissions(new String[]{CAMERA},3);
            }
            @Override public void onPermissionRequestCanceled(PermissionRequest p){
                if(p==cameraRequest)cameraRequest=null;
            }
            @Override public boolean onShowFileChooser(WebView w,ValueCallback<Uri[]> cb,FileChooserParams p){
                if(picker!=null)picker.onReceiveValue(null);
                picker=cb;
                try{
                    String type="*/*";
                    for(String accept:p.getAcceptTypes())if(accept.startsWith("image/"))type="image/*";
                    startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType(type)
                      .putExtra(Intent.EXTRA_LOCAL_ONLY,true),1);
                }catch(ActivityNotFoundException|SecurityException e){
                    picker.onReceiveValue(null);picker=null;
                    toast("无法打开系统文件选择器，请检查文件管理器");
                }
                return true;
            }
        });
        web.addJavascriptInterface(new Export(),"AndroidPact");web.loadUrl(HOME);
    }
    public final class Export {
        // Only the packaged document can reach this bridge. Every switch that
        // changes enforcement needs a separate local user action.
        @JavascriptInterface public String locks(String op,String id,String value){
            try{
                if(!trusted||op==null||id==null||value==null||id.length()>512||value.length()>2048)
                    throw new IOException("页面不可用，请重试。");
                JSONObject reply=new JSONObject();
                if(op.equals("state"))return local.overview().toString();
                if(op.equals("inbox")){local.receive(id,value);return reply.toString();}
                if(op.equals("retire")){local.retire(id);return reply.toString();}
                if(!foreground)throw new IOException("请回到 PactLock 确认。");
                if(op.equals("apps"))return reply.put("apps",local.applications()).toString();
                if(op.equals("draft"))return local.create(id).toString();
                if(op.equals("drop")){local.drop(id);return reply.toString();}
                if(op.equals("retry")||op.equals("usage")||op.equals("overlay")){
                    runOnUiThread(()->{
                        if(!localPage()||!foreground)return;
                        if(op.equals("retry")){LocalGuard.refresh(MainActivity.this);return;}
                        Intent setting=new Intent(op.equals("usage")?Settings.ACTION_USAGE_ACCESS_SETTINGS:Settings.ACTION_MANAGE_OVERLAY_PERMISSION);
                        setting.setData(Uri.parse("package:"+getPackageName()));
                        try{startActivity(setting);}catch(ActivityNotFoundException|SecurityException e){
                            try{setting.setData(null);startActivity(setting);}
                            catch(ActivityNotFoundException|SecurityException ignored){toast("请在系统设置的特殊应用权限中为 PactLock 授权。");}
                        }
                    });
                    return reply.toString();
                }
                if(op.equals("lock")||op.equals("unlock")){
                    boolean release=op.equals("unlock");
                    JSONObject record=local.review(id,release);
                    String name=record.getString("label")+"\n"+record.getString("pkg");
                    runOnUiThread(()->{
                        if(!localPage()||!foreground)return;
                        new AlertDialog.Builder(MainActivity.this)
                            .setTitle(release?"确认解锁？":"确认锁定？")
                            .setMessage(name+"\n\n"+(release?"已经核实原保管人的解锁许可。":
                              "PactLock 会在本机检查前台应用，在这个应用启动后显示锁定页。卸载重装后仍按包名和签名匹配。请保持使用情况访问、悬浮窗和后台防护开启。"))
                            .setNegativeButton("取消",null).setPositiveButton(release?"确认解锁":"确认锁定",(dialog,index)->{
                                if(!localPage()||!foreground)return;
                                try{
                                    local.complete(id,release);
                                    if(!release&&localPage())web.evaluateJavascript("window.dispatchEvent(new Event('pact-lock-completed'))",null);
                                }
                                catch(Exception error){toast("操作未完成，请核对授权和应用状态。");}
                                signalLocal();
                                if(web!=null)web.postDelayed(MainActivity.this::signalLocal,850);
                            }).show();
                    });
                    return reply.toString();
                }
                throw new IOException("无效操作。");
            }catch(Exception error){
                return "{\"error\":"+JSONObject.quote(error instanceof IOException?error.getMessage():"操作未完成，请检查应用或签名。")+"}";
            }
        }
        @JavascriptInterface public void openProject(){
            runOnUiThread(()->{
                if(!localPage())return;
                Uri project=Uri.parse("https://github.com/Sloan-Yang/PactLock");
                try{startActivity(new Intent(Intent.ACTION_VIEW,project));}
                catch(ActivityNotFoundException|SecurityException ignored){toast("请在浏览器中打开 "+project);}
            });
        }
        @JavascriptInterface public void enableNotifications(){
            runOnUiThread(()->{
                if(!localPage())return;
                if(android.os.Build.VERSION.SDK_INT>=33&&!permitted(NOTICES))
                    requestPermissions(new String[]{NOTICES},4);
                else toast(getSystemService(NotificationManager.class).areNotificationsEnabled()?
                    "系统通知已开启":"请在系统设置中允许 PactLock 发送通知。");
            });
        }
        @JavascriptInterface public void notice(){
            runOnUiThread(()->{
                if(!localPage()||(android.os.Build.VERSION.SDK_INT>=33&&!permitted(NOTICES)))return;
                Intent intent=new Intent(MainActivity.this,MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP|Intent.FLAG_ACTIVITY_CLEAR_TOP);
                PendingIntent open=PendingIntent.getActivity(MainActivity.this,0,intent,PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT);
                Notification notice=new Notification.Builder(MainActivity.this,CHANNEL)
                  .setSmallIcon(android.R.drawable.ic_dialog_info).setContentTitle("PactLock")
                  .setContentText("有新的申请或回复，请在本机查看。").setContentIntent(open)
                  .setVisibility(Notification.VISIBILITY_PRIVATE).setAutoCancel(true).build();
                try{getSystemService(NotificationManager.class).notify(1,notice);}catch(SecurityException ignored){}
            });
        }
        @JavascriptInterface public void save(String name,String raw){
            saveDocument(name,raw,false);
        }
        @JavascriptInterface public void savePaired(String name,String raw){
            saveDocument(name,raw,true);
        }
        private void saveDocument(String name,String raw,boolean paired){
            if(name==null||raw==null||raw.length()>8192||!raw.startsWith("Pact1-")||
                (paired&&(!raw.startsWith("Pact1-key|")||!name.endsWith(".pkey")))||
                !name.matches("Pact-[a-fA-F0-9]{8}\\.(pkey|receipt|release)"))return;
            runOnUiThread(()->{
                if(!localPage()||pending!=null){if(paired)saveResult(false);return;}
                pending=raw;pairedSave=paired;
                try{
                    startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                      .setType("application/octet-stream").putExtra(Intent.EXTRA_TITLE,name)
                      .putExtra(Intent.EXTRA_LOCAL_ONLY,true),2);
                }catch(ActivityNotFoundException|SecurityException e){
                    pending=null;pairedSave=false;
                    if(paired)saveResult(false);
                    toast("无法打开系统保存窗口，请检查文件管理器");
                }
            });
        }
    }
    private void saveResult(boolean ok){
        web.evaluateJavascript("window.pactSaved && window.pactSaved("+(ok?"true":"false")+")",null);
    }
    @Override protected void onActivityResult(int request,int result,Intent data){
        super.onActivityResult(request,result,data);
        Uri u=result==RESULT_OK && data!=null?data.getData():null;
        if(u!=null && !"content".equals(u.getScheme()))u=null;
        if(request==1 && picker!=null){picker.onReceiveValue(u==null?null:new Uri[]{u});picker=null;}
        if(request==2 && pending!=null){
            byte[] bytes=pending.getBytes(StandardCharsets.UTF_8);
            boolean paired=pairedSave, saved=false;
            pending=null;pairedSave=false;
            try{
                if(u==null)return;
                try(OutputStream out=getContentResolver().openOutputStream(u,"wt")){
                    if(out==null)throw new IOException();
                    out.write(bytes);out.flush();
                }
                if(paired)try(InputStream in=getContentResolver().openInputStream(u)){
                    if(in==null)throw new IOException();
                    BufferedInputStream buffered=new BufferedInputStream(in);
                    for(byte value:bytes)if(buffered.read()!=(value&255))throw new IOException();
                    if(buffered.read()!=-1)throw new IOException();
                }
                saved=true;toast("文件已保存");
            }catch(IOException|SecurityException ex){toast("无法确认文件保存，请检查目标位置");}
            finally{
                java.util.Arrays.fill(bytes,(byte)0);
                if(paired)saveResult(saved);
            }
        }
    }
    @Override protected void onDestroy(){
        trusted=false;
        if(cameraRequest!=null){cameraRequest.deny();cameraRequest=null;}
        if(picker!=null){picker.onReceiveValue(null);picker=null;}
        web.removeJavascriptInterface("AndroidPact");web.destroy();web=null;
        super.onDestroy();
    }
}
