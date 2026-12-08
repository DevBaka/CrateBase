package de.cratebase.mobile;
import android.os.*;
import androidx.media3.common.*;
import org.json.*;
import java.util.*;

/** Native foreground-service audio follows the same authoritative room as web listeners. */
@androidx.annotation.OptIn(markerClass=androidx.media3.common.util.UnstableApi.class)
public final class SharedListening {
    private final PlaybackService service;private final Api api;private final Handler main;
    public boolean active;public boolean outputHere=true;public long root;private boolean fetching;private int generation;private String identity="";
    private JSONObject state=new JSONObject();private long lastSample,lastPosition,lastCorrection;private boolean lastPlaying;private String audioError="";private int retries;private long retryAt;
    public SharedListening(PlaybackService service,Api api,Handler main){this.service=service;this.api=api;this.main=main;}
    private boolean claimOutput;private java.time.Instant acceptedSnapshot;
    public void join(){claimOutput=true;outputHere=true;begin();refresh();}
    public void joinFromDevice(){outputHere=true;identity="";begin();refresh();}
    private void begin(){if(active)return;service.savePrivateResume();service.remoteMode=false;api.settings.edit().putBoolean("desktopPlayback",false).putBoolean("sharedListening",true).apply();active=true;acceptedSnapshot=null;generation++;identity="";service.player.pause();service.current=null;service.status="Shared Listening verbinden …";service.publish();}
    public void play(long id,JSONObject query){if(!active)claimOutput=true;begin();final int epoch=generation;PlaybackService.IO.execute(()->{try{JSONObject result=(JSONObject)api.call("POST","/api/listening/play"+rootQuery(),Api.json("trackId",id,"query",query,"mode",state.optString("playbackMode","order").equals("off")?"order":state.optString("playbackMode","order")));main.post(()->{if(active&&generation==epoch)apply(result);});}catch(Exception e){error(epoch,e);}});}
    public void leave(boolean restore){api.settings.edit().putBoolean("sharedListening",false).apply();if(service.outputDevices!=null)service.outputDevices.release();claimOutput=false;active=false;generation++;identity="";service.player.stop();service.player.clearMediaItems();service.current=null;if(restore)service.restorePrivateResume();service.status="Eigene Session";service.publish();}
    public void refresh(){if(!active||fetching)return;fetching=true;final int epoch=generation;PlaybackService.IO.execute(()->{try{JSONObject result=api.get("/api/listening/room"+rootQuery());main.post(()->{if(active&&generation==epoch)apply(result);});}catch(Exception e){error(epoch,e);}finally{main.post(()->fetching=false);}});}
    public void command(String action,Long position){if(!active)return;final int epoch=generation;PlaybackService.IO.execute(()->{try{JSONObject result=(JSONObject)api.call("POST","/api/listening/room"+rootQuery(),Api.json("action",action,"revision",state.optLong("revision"),"operation",UUID.randomUUID().toString(),"positionMs",position));main.post(()->{if(active&&generation==epoch)apply(result);});}catch(Exception e){error(epoch,e);}});}
    private void error(int epoch,Exception e){main.post(()->{if(active&&generation==epoch){service.status="Hörraum: "+e.getMessage();service.publish();}});}
    public void playbackError(PlaybackException error){audioError=PlaybackErrors.message(error);retryAt=SystemClock.elapsedRealtime()+3000;service.status="Hörraum-Audio: "+audioError;service.publish();}
    public void ready(){audioError="";retries=0;}
    private String rootQuery(){return root>0?"?root="+root:"";}
    public long position(){return Math.min(duration(),Math.max(0,lastPosition+(lastPlaying?SystemClock.elapsedRealtime()-lastSample:0)));}
    public boolean playing(){return lastPlaying;}
    public long duration(){JSONObject track=state.optJSONObject("track");return track==null?0:track.optLong("durationMs");}
    private void apply(JSONObject result){
        try{String stamp=result.optString("serverUtc","");if(!stamp.isEmpty()){var instant=java.time.Instant.parse(stamp);if(acceptedSnapshot!=null&&(instant.isBefore(acceptedSnapshot)||instant.equals(acceptedSnapshot)&&result.optLong("revision")<state.optLong("revision")))return;acceptedSnapshot=instant;}}catch(java.time.format.DateTimeParseException ignored){}
        state=result;root=result.optLong("rootId",root);if(claimOutput&&root>0){claimOutput=false;outputHere=false;service.outputDevices.claim(root);}JSONObject track=result.optJSONObject("track");if(track==null){service.player.pause();service.current=null;service.status="Hörraum · noch kein Track";service.publish();return;}
        JSONObject current=Api.json("id",track.optLong("id"),"displayTitle",track.optString("title"),"displayArtist",track.optString("artist"),"durationMs",track.optLong("durationMs"));
        try{for(String key:TrackFlags.KEYS)current.put(TrackFlags.property(key),track.optBoolean(key));}catch(JSONException ignored){}
        service.current=current;long expected=Math.max(0,result.optLong("positionMs"));JSONObject mix=result.optJSONObject("mix");JSONArray queue=result.optJSONArray("queue");int index=result.optInt("index",-1);JSONObject entry=queue==null?null:queue.optJSONObject(index);
        if(!outputHere){identity="";lastPosition=expected;lastPlaying=result.optBoolean("playing");lastSample=SystemClock.elapsedRealtime();service.player.pause();service.status="Shared Listening · Ausgabe auf "+service.outputDevices.selectedName();service.publish();return;}
        String radio=result.isNull("continuousAudioKey")?"":result.optString("continuousAudioKey","");if(!radio.matches("[0-9a-fA-F]{32}"))radio="";
        String nextIdentity=audioIdentity(track,entry,mix,radio,api.bitrate());
        long stamp=SystemClock.elapsedRealtime();boolean jump=lastSample>0&&Math.abs(expected-(lastPosition+(lastPlaying?stamp-lastSample:0)))>2500;
        boolean changed=!identity.equals(nextIdentity);
        if(!radio.isEmpty()&&!changed&&audioError.isEmpty()&&service.player.getPlaybackState()==Player.STATE_ENDED&&result.optBoolean("playing")){audioError="Live-Verbindung beendet";retryAt=stamp+1000;}
        if(!changed&&!audioError.isEmpty()&&(stamp<retryAt||retries>=3)){service.status="Hörraum-Audio: "+audioError+(retries>=3?" · bitte erneut verbinden":" · erneuter Versuch …");service.publish();return;}
        if(changed||!audioError.isEmpty()){
            if(changed){retries=0;audioError="";}else retries++;identity=nextIdentity;String path=!radio.isEmpty()?"/api/listening/radio/"+radio:mix==null?"/api/stream/"+track.optLong("id"):"/api/listening/mix/"+mix.optString("key");
            MediaItem item=new MediaItem.Builder().setMediaId(track.optString("id")).setUri(api.base()+path+"?bitrate="+api.bitrate()+(!radio.isEmpty()||mix!=null?"&root="+root:"")).setMediaMetadata(new MediaMetadata.Builder().setTitle(track.optString("title")).setArtist(track.optString("artist")).build()).build();
            service.player.setMediaItem(item,radio.isEmpty()?expected:0);service.player.prepare();
        }else if(radio.isEmpty()&&(jump||Math.abs(service.player.getCurrentPosition()-expected)>8000&&stamp-lastCorrection>30000&&service.player.getPlaybackState()!=Player.STATE_ENDED)){service.player.seekTo(expected);lastCorrection=stamp;}
        if(result.optBoolean("playing")){if(service.player.getPlaybackState()!=Player.STATE_ENDED)service.player.play();}else service.player.pause();
        lastSample=stamp;lastPosition=expected;lastPlaying=result.optBoolean("playing");service.status="Shared Listening · "+result.optString("mixStatus","");service.sharedStateChanged();service.publish();
    }
    static String audioIdentity(JSONObject track,JSONObject entry,JSONObject mix,String radio,int bitrate){return !radio.isEmpty()?"radio:"+radio+":"+bitrate:track.optLong("id")+":"+(entry==null?"":entry.optString("id"))+":"+(mix==null?"":mix.optString("key"))+":"+bitrate;}
}
