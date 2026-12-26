package org.pactlock;

import android.app.*;
import android.app.usage.*;
import android.content.*;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.widget.*;
import java.util.*;
import org.json.JSONObject;

/** Visible personal-device guard. Checks only recent foreground changes.
 * No accessibility API, screenshots, content inspection or remote commands.
 * The system navigation bar and notification shade always remain usable.
 */
public final class LocalGuard extends Service {
    private static final String CHANNEL="local-protection";
    static volatile boolean running;
    private final Handler handler=new Handler(Looper.getMainLooper());
    private UsageStatsManager usage;
    private WindowManager windows;
    private LocalLocks store;
    private Map<String,JSONObject> rules=Collections.emptyMap();
    private long from;
    private String foreground="",blocked="";
    private View cover;
    private boolean listening;
    static void refresh(Context context) {
        boolean needed=!new LocalLocks(context).locked().isEmpty()&&LocalLocks.permitted(context);
        Intent it=new Intent(context,LocalGuard.class);
        if(!needed){context.stopService(it);return;}
        try {context.startForegroundService(it);}
        catch(IllegalStateException|SecurityException denied){/* MainActivity reports paused protection. */}
    }
    @Override public IBinder onBind(Intent i){return null;}
    @Override public void onCreate(){
        super.onCreate();
        store=new LocalLocks(this);
        usage=getSystemService(UsageStatsManager.class);
        windows=getSystemService(WindowManager.class);
        getSystemService(NotificationManager.class).createNotificationChannel(
          new NotificationChannel(CHANNEL,"本机应用防护",NotificationManager.IMPORTANCE_LOW));
    }
    private Intent openApp(){
        return new Intent(this,MainActivity.class).setAction("org.pactlock.LOCAL")
          .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK|Intent.FLAG_ACTIVITY_CLEAR_TOP|Intent.FLAG_ACTIVITY_SINGLE_TOP);
    }
    @Override public int onStartCommand(Intent it,int flags,int id){
        Notification notice=new Notification.Builder(this,CHANNEL).setSmallIcon(getApplicationInfo().icon)
            .setContentTitle("PactLock · 本机应用防护").setContentText("正在拦截已锁定的应用。点此查看委托。")
            .setContentIntent(PendingIntent.getActivity(this,21,openApp(),PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT))
            .setVisibility(Notification.VISIBILITY_PRIVATE).setOngoing(true).build();
        try{startForeground(21,notice);}catch(RuntimeException refused){stopSelf();return START_NOT_STICKY;}
        rules=store.locked();
        if(rules.isEmpty()||!LocalLocks.permitted(this)){stopSelf();return START_NOT_STICKY;}
        if(!listening){
            IntentFilter filter=new IntentFilter();
            filter.addAction(Intent.ACTION_PACKAGE_ADDED);filter.addAction(Intent.ACTION_PACKAGE_REMOVED);
            filter.addAction(Intent.ACTION_PACKAGE_REPLACED);filter.addAction(Intent.ACTION_PACKAGE_CHANGED);
            filter.addDataScheme("package");
            if(Build.VERSION.SDK_INT>=33)registerReceiver(packages,filter,Context.RECEIVER_NOT_EXPORTED);
            else registerReceiver(packages,filter);
            listening=true;
        }
        running=true;
        handler.removeCallbacks(scan);from=0;foreground="";remove();
        handler.post(scan);
        return START_STICKY;
    }
    private final BroadcastReceiver packages=new BroadcastReceiver(){
        @Override public void onReceive(Context context,Intent it){
            if(it.getData()!=null&&rules.containsKey(it.getData().getSchemeSpecificPart())){
                from=0;foreground="";remove();
            }
        }
    };
    private final Runnable scan=new Runnable(){
        @Override public void run(){
            try{
                if(!LocalLocks.permitted(LocalGuard.this)){stopSelf();return;}
                if(!getSystemService(PowerManager.class).isInteractive()||
                  getSystemService(KeyguardManager.class).isKeyguardLocked()){
                    from=0;remove();handler.postDelayed(this,1200);return;
                }
                long now=System.currentTimeMillis();
                if(from==0||now<from){foreground="";from=now-120000;}
                UsageEvents events=usage.queryEvents(from,now+1);
                from=now-1000; // tolerate delayed delivery and equal timestamps
                if(events==null){remove();handler.postDelayed(this,500);return;}
                UsageEvents.Event e=new UsageEvents.Event();
                while(events.hasNextEvent()){
                    events.getNextEvent(e);
                    String pkg=e.getPackageName();
                    if(e.getEventType()==UsageEvents.Event.MOVE_TO_FOREGROUND)foreground=pkg;
                    if(e.getEventType()==UsageEvents.Event.MOVE_TO_BACKGROUND&&Objects.equals(pkg,foreground))foreground="";
                }
                JSONObject row=rules.get(foreground);
                if(row==null)remove();
                else if(!foreground.equals(blocked)){
                    remove();
                    if(store.matches(row))showCover(foreground,row.optString("label"));
                }
            }catch(RuntimeException failed){remove();running=false;stopSelf();return;}
            handler.postDelayed(this,350);
        }
    };
    private int dp(int size){return Math.round(size*getResources().getDisplayMetrics().density);}
    private TextView text(LinearLayout layout,String title,int size,int color,boolean bold){
        TextView v=new TextView(this);
        v.setText(title);v.setGravity(Gravity.CENTER);v.setTextSize(size);v.setTextColor(color);
        if(bold)v.setTypeface(android.graphics.Typeface.DEFAULT_BOLD);
        v.setPadding(dp(12),dp(9),dp(12),dp(9));
        layout.addView(v,new LinearLayout.LayoutParams(-1,-2));
        return v;
    }
    private void showCover(String pkg,String name){
        if(!Settings.canDrawOverlays(this))return;
        LinearLayout layout=new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);layout.setGravity(Gravity.CENTER);
        layout.setPadding(dp(30),dp(16),dp(30),dp(16));layout.setBackgroundColor(Color.rgb(17,63,59));
        text(layout,"PactLock",18,0xffb9efa8,true);
        text(layout,"应用已锁定",28,Color.WHITE,true);
        text(layout,name,16,0xffdcf2e8,false);
        text(layout,"请在 PactLock 中向保管人申请解锁。",14,0xffdcf2e8,false);
        Button home=new Button(this);home.setText("返回桌面");home.setTextColor(0xff104c43);
        home.setBackgroundTintList(android.content.res.ColorStateList.valueOf(0xffe6f6e8));
        home.setOnClickListener(v->navigate(new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)));
        LinearLayout.LayoutParams params=new LinearLayout.LayoutParams(-1,dp(58));params.topMargin=dp(26);
        layout.addView(home,params);
        TextView app=text(layout,"打开 PactLock",16,Color.WHITE,true);
        app.setMinHeight(dp(52));app.setOnClickListener(v->navigate(openApp()));
        WindowManager.LayoutParams window=new WindowManager.LayoutParams(-1,-1,
          WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE,
          PixelFormat.OPAQUE);
        window.setTitle("PactLock 本机应用防护");
        windows.addView(layout,window);cover=layout;blocked=pkg;
    }
    private void navigate(Intent action){
        try{startActivity(action);}
        catch(RuntimeException ignored){Toast.makeText(this,"请通过系统导航键返回桌面。",Toast.LENGTH_SHORT).show();}
    }
    private void remove(){
        if(cover!=null)try{windows.removeViewImmediate(cover);}catch(IllegalArgumentException ignored){}
        cover=null;blocked="";
    }
    @Override public void onDestroy(){
        running=false;
        handler.removeCallbacksAndMessages(null);remove();
        if(listening){unregisterReceiver(packages);listening=false;}
        stopForeground(STOP_FOREGROUND_REMOVE);
        super.onDestroy();
    }
    public static final class Boot extends BroadcastReceiver{
        @Override public void onReceive(Context context,Intent it){
            if(Intent.ACTION_BOOT_COMPLETED.equals(it.getAction())||Intent.ACTION_MY_PACKAGE_REPLACED.equals(it.getAction()))
                refresh(context);
        }
    }
}
