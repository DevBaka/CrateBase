package de.cratebase.mobile;
import android.content.Context;
import androidx.test.core.app.ActivityScenario;
import androidx.test.platform.app.InstrumentationRegistry;
import androidx.test.ext.junit.runners.AndroidJUnit4;
import org.junit.*;
import org.junit.runner.RunWith;
import org.json.*;
import java.util.concurrent.atomic.*;
import static org.junit.Assert.*;
/** Isolated USB server only. Host restores the phone's previous preferences after instrumentation. */
@RunWith(AndroidJUnit4.class)
public final class SharedListeningDeviceTest {
    @Test public void nativeRoomAudioTagsFiltersAndPrivacy()throws Exception{
        Context context=InstrumentationRegistry.getInstrumentation().getTargetContext();Api api=new Api(context);
        api.configure("http://127.0.0.1:5875","cratebase-usb-test-only-not-a-real-library-key",true);
        JSONObject query=Api.json("source",Api.json("kind",0,"name","Test library"),"search","USB-Testton","searchField","all","filters",new JSONArray().put(Api.json("field","duration","operator",5,"value","10")),"limit",100);
        JSONArray tracks=((JSONObject)api.call("POST","/api/tracks/query",query)).getJSONArray("tracks");assertTrue(tracks.length()>0);long id=tracks.getJSONObject(0).getLong("id");
        try{
            InstrumentationRegistry.getInstrumentation().runOnMainSync(()->context.startService(new android.content.Intent(context,PlaybackService.class)));
            waitFor(()->PlaybackService.live!=null);
            InstrumentationRegistry.getInstrumentation().runOnMainSync(()->PlaybackService.live.shared.play(id,query));
            waitFor(()->{AtomicBoolean result=new AtomicBoolean();InstrumentationRegistry.getInstrumentation().runOnMainSync(()->result.set(PlaybackService.live.sharedMode()&&PlaybackService.live.player.isPlaying()));return result.get();});
            assertEquals(id,api.get("/api/listening/room").getJSONObject("track").getLong("id"));
            api.call("POST","/api/listening/room",Api.json("action","pause","revision",0,"operation",java.util.UUID.randomUUID().toString()));
            waitFor(()->{AtomicBoolean paused=new AtomicBoolean();InstrumentationRegistry.getInstrumentation().runOnMainSync(()->paused.set(!PlaybackService.live.player.isPlaying()));return paused.get();});
            for(String tag:TrackFlags.KEYS){InstrumentationRegistry.getInstrumentation().runOnMainSync(()->PlaybackService.live.toggleFlag(tag));waitFor(()->api.get("/api/tracks/"+id).optBoolean(TrackFlags.property(tag)));}
            InstrumentationRegistry.getInstrumentation().runOnMainSync(()->PlaybackService.live.setPublicSession(false));
            assertFalse(api.settings.getBoolean("publicSession",true));
            api.call("POST","/api/listening/room",Api.json("action","pause","revision",0,"operation",java.util.UUID.randomUUID().toString()));
            waitFor(()->{AtomicBoolean paused=new AtomicBoolean();InstrumentationRegistry.getInstrumentation().runOnMainSync(()->paused.set(!PlaybackService.live.player.isPlaying()));return paused.get();});
            api.call("POST","/api/listening/room",Api.json("action","resume","revision",0,"operation",java.util.UUID.randomUUID().toString()));
            waitFor(()->{AtomicBoolean playing=new AtomicBoolean();InstrumentationRegistry.getInstrumentation().runOnMainSync(()->playing.set(PlaybackService.live.player.isPlaying()));return playing.get();});
            InstrumentationRegistry.getInstrumentation().runOnMainSync(()->PlaybackService.live.shared.leave(true));
            assertFalse(PlaybackService.live.sharedMode());
        }finally{InstrumentationRegistry.getInstrumentation().runOnMainSync(()->{if(PlaybackService.live!=null)PlaybackService.live.disconnect();});}
    }
    private interface Condition{boolean get()throws Exception;}
    private static void waitFor(Condition condition)throws Exception{long deadline=android.os.SystemClock.elapsedRealtime()+20000;while(android.os.SystemClock.elapsedRealtime()<deadline){if(condition.get())return;Thread.sleep(100);}fail("Native room workflow timed out");}
}
