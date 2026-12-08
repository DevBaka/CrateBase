package de.cratebase.mobile;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;
import org.json.JSONObject;
import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class) @Config(sdk=28)
public class SharedAudioIdentityTest {
    @Test public void automaticSongAndMixMetadataChangesDoNotPrepareAnotherAudioItem() throws Exception {
        var controller=org.robolectric.Robolectric.buildService(PlaybackService.class).create();
        try {
            PlaybackService service=controller.get();new Api(service).settings.edit().putString("url","http://127.0.0.1:9").putBoolean("lan",true).apply();
            service.shared.active=true;service.shared.outputHere=true;
            var apply=SharedListening.class.getDeclaredMethod("apply",JSONObject.class);apply.setAccessible(true);
            String key="123456789012345678901234567890ab";
            apply.invoke(service.shared,Api.json("continuousAudioKey",key,"playing",false,"positionMs",12000,"rootId",1,"track",Api.json("id",1,"title","First","durationMs",240000)));
            var audioItem=service.player.getCurrentMediaItem();assertNotNull(audioItem);
            apply.invoke(service.shared,Api.json("continuousAudioKey",key,"playing",false,"positionMs",45000,"rootId",1,"mix",Api.json("key","new-render"),"track",Api.json("id",2,"title","Next","durationMs",300000)));
            assertSame(audioItem,service.player.getCurrentMediaItem());assertEquals(45000,service.shared.position());assertEquals(300000,service.shared.duration());assertEquals(2,service.current.optLong("id"));
        } finally {controller.destroy();}
    }
    @Test public void delayedSnapshotCannotRestorePreviousTrack() throws Exception {
        var controller=org.robolectric.Robolectric.buildService(PlaybackService.class).create();
        try {
            var service=controller.get();service.shared.active=true;service.shared.outputHere=false;
            var apply=SharedListening.class.getDeclaredMethod("apply",JSONObject.class);apply.setAccessible(true);
            apply.invoke(service.shared,Api.json("serverUtc","2026-12-01T10:00:02Z","revision",12,"positionMs",9000,"playing",false,"rootId",1,"track",Api.json("id",42,"title","New","durationMs",180000)));
            apply.invoke(service.shared,Api.json("serverUtc","2026-12-01T10:00:01Z","revision",11,"positionMs",1000,"playing",true,"rootId",1,"track",Api.json("id",41,"title","Old","durationMs",180000)));
            assertEquals(42,service.current.optLong("id"));assertEquals(9000,service.shared.position());assertFalse(service.shared.playing());
            apply.invoke(service.shared,Api.json("serverUtc","2026-12-01T10:00:03Z","revision",1,"positionMs",500,"playing",false,"rootId",1,"track",Api.json("id",43,"title","After restart","durationMs",180000)));
            assertEquals(43,service.current.optLong("id"));assertEquals(500,service.shared.position());
        } finally {controller.destroy();}
    }
    @Test public void automaticTracksAndRendersRetainLiveInput() {
        String key="123456789012345678901234567890ab";
        String first=SharedListening.audioIdentity(Api.json("id",1),Api.json("id","entry-a"),null,key,320);
        assertEquals(first,SharedListening.audioIdentity(Api.json("id",2),Api.json("id","entry-b"),Api.json("key","mix-b"),key,320));
        assertNotEquals(first,SharedListening.audioIdentity(Api.json("id",2),null,null,"abcdef789012345678901234567890ab",320));
        assertNotEquals(first,SharedListening.audioIdentity(Api.json("id",2),null,null,key,160));
    }
    @Test public void legacyServersStillUseTrackAndMixIdentity() {
        JSONObject track=Api.json("id",1);String first=SharedListening.audioIdentity(track,Api.json("id","entry-a"),null,"",320);
        assertNotEquals(first,SharedListening.audioIdentity(track,Api.json("id","entry-b"),null,"",320));
        assertNotEquals(first,SharedListening.audioIdentity(track,Api.json("id","entry-a"),Api.json("key","mix"),"",320));
    }
    @Test public void liveInputExposesSongMetadataAndClockToSystemControls() throws Exception {
        var controller=org.robolectric.Robolectric.buildService(PlaybackService.class).create();
        try {
            PlaybackService service=controller.get();service.shared.active=true;service.shared.outputHere=false;
            var apply=SharedListening.class.getDeclaredMethod("apply",JSONObject.class);apply.setAccessible(true);
            apply.invoke(service.shared,Api.json("playing",false,"positionMs",12000,"rootId",1,"track",Api.json("id",2,"title","Current song","artist","Current artist","durationMs",240000)));
            var field=PlaybackService.class.getDeclaredField("sessionPlayer");field.setAccessible(true);RemoteSessionPlayer player=(RemoteSessionPlayer)field.get(service);
            assertEquals(240000,player.getDuration());assertEquals(12000,player.getCurrentPosition());assertEquals("Current song",player.getMediaMetadata().title.toString());
        } finally {controller.destroy();}
    }
}
