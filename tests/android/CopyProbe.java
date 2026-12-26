package org.pactlock;

import android.app.Activity;
import android.content.pm.ApplicationInfo;
import android.os.Bundle;
import android.os.Handler;
import android.widget.TextView;
import org.json.JSONObject;
import java.io.*;
import java.nio.charset.StandardCharsets;

/** Runs only in a disposable debug fixture with its own application id. */
public final class CopyProbe extends Activity {
    private static final String TARGET = "org.pactfixture.target";
    private void check(boolean valid) { if (!valid) throw new AssertionError("unexpected lock state"); }
    private void write(String name,String value) throws IOException {
        try(FileOutputStream out=openFileOutput(name,MODE_PRIVATE)){
            out.write(value.getBytes(StandardCharsets.UTF_8));
        }
    }
    private String read(String name) throws IOException {
        try(BufferedReader in=new BufferedReader(new InputStreamReader(openFileInput(name),StandardCharsets.UTF_8))){
            return in.readLine();
        }
    }
    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        TextView text=new TextView(this); text.setText("PactLock disposable test");setContentView(text);
        new Handler(getMainLooper()).postDelayed(()->{
            try{
                String op=getIntent().getStringExtra("op");
                check(getPackageName().equals("org.pactlock.copytest") && (getApplicationInfo().flags&ApplicationInfo.FLAG_DEBUGGABLE)!=0);
                LocalLocks db=new LocalLocks(this);
                check(LocalLocks.permitted(this));
                if("select".equals(op)){
                    check(db.applications().toString().contains(TARGET));
                    check(!db.applications().toString().contains(getPackageName()));
                    JSONObject row=db.create(TARGET);
                    db.drop(row.getString("id"));
                    JSONObject r=db.create(TARGET);
                    check(!row.getString("id").equals(r.getString("id")));
                    write("request","Pact1-request|"+r.getString("id")+"|"+r.getString("name"));
                }else{
                    JSONObject r=db.overview().getJSONArray("rows").getJSONObject(0);
                    String id=r.getString("id");
                    if("lock".equals(op)){
                        boolean rejected=false;
                        try{ db.receive(id,read("invalid")); }catch(Exception e){rejected=true;}
                        check(rejected);
                        db.receive(id,read("receipt"));
                        check(db.locked().isEmpty());
                        db.complete(id,false);
                        check(db.locked().containsKey(TARGET));
                        rejected=false;
                        try{ db.drop(id); }catch(Exception e){rejected=true;}
                        check(rejected);
                    }else if("permit".equals(op)){
                        db.receive(id,read("release"));
                        check(db.locked().containsKey(TARGET));
                        check("permitted".equals(db.review(id,true).getString("stage")));
                    }else if("unlock".equals(op)){
                        db.complete(id,true);
                        check(db.locked().isEmpty());
                        db.retire(id);
                    }else if("status".equals(op)){
                        check(db.locked().containsKey(TARGET));
                        check(db.matches(r)&&LocalGuard.running);
                    }else throw new IllegalArgumentException("unknown test");
                }
                text.setText("PASS "+op);
                write("status","PASS "+op);
            }catch(Throwable failure){
                text.setText(failure.toString());
                try{ write("status","ERROR "+failure); }catch(IOException ignored){}
            }
        },600);
    }
}
