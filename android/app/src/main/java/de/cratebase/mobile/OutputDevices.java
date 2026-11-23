package de.cratebase.mobile;
import android.os.*;
import org.json.*;
import java.util.*;
/** Private owner-account endpoint list; independent of visible room participants. */
public final class OutputDevices {
 private final PlaybackService service;private final Api api;private final Handler main;private boolean fetching;private long revision=-1,volumeRevision=-1;
 public final String id;public JSONObject state=new JSONObject();
 public OutputDevices(PlaybackService service,Api api,Handler main){this.service=service;this.api=api;this.main=main;String stored=api.settings.getString("outputDeviceId","");if(stored.isEmpty()){stored="android:"+UUID.randomUUID();api.settings.edit().putString("outputDeviceId",stored).apply();}id=stored;}
 public void poll(){if(fetching||!api.configured())return;fetching=true;Api.NETWORK.execute(()->{try{JSONObject result=(JSONObject)api.call("POST","/api/listening/devices/register",Api.json("id",id,"name",Build.MANUFACTURER+" "+Build.MODEL,"kind","android","volume",Math.round(service.player.getVolume()*100)));main.post(()->apply(result));}catch(Exception ignored){}finally{main.post(()->fetching=false);}});}
 private void apply(JSONObject result){if(!state.optString("epoch").equals(result.optString("epoch"))){revision=-1;volumeRevision=-1;}state=result;long vr=result.optLong("volumeRevision");if(!result.isNull("desiredVolume")&&vr>volumeRevision){volumeRevision=vr;service.player.setVolume((float)(result.optDouble("desiredVolume")/100));}
  if(result.optLong("revision")>revision){revision=result.optLong("revision");long root=result.optLong("roomRoot");if(root>0&&id.equals(result.optString("selectedId"))){service.shared.root=root;service.shared.outputHere=true;service.shared.joinFromDevice();service.shared.refresh();}else if(service.sharedMode()){service.shared.outputHere=false;service.player.pause();service.status="Shared Listening · Ausgabe auf "+selectedName();service.publish();}}
 }
 public String selectedName(){String selected=state.optString("selectedId");JSONArray devices=state.optJSONArray("devices");if(devices!=null)for(int i=0;i<devices.length();i++){JSONObject d=devices.optJSONObject(i);if(d.optString("id").equals(selected))return d.optString("name");}return "diesem Handy";}
 public void release(){Api.NETWORK.execute(()->{try{api.call("POST","/api/listening/devices/release",Api.json("id",id));}catch(Exception ignored){}});}
 public void claim(long root){Api.NETWORK.execute(()->{try{api.call("POST","/api/listening/devices/register",Api.json("id",id,"name",Build.MANUFACTURER+" "+Build.MODEL,"kind","android","volume",Math.round(service.player.getVolume()*100)));JSONObject result=(JSONObject)api.call("POST","/api/listening/devices/select",Api.json("id",id,"root",root));main.post(()->apply(result));}catch(Exception e){main.post(()->{service.status="Geräteausgabe: "+e.getMessage();service.publish();});}});}
 public void select(String device,long root){if(root<=0){service.status="Zuerst einem Hörraum beitreten.";service.publish();return;}Api.NETWORK.execute(()->{try{JSONObject result=(JSONObject)api.call("POST","/api/listening/devices/select",Api.json("id",device,"root",root));main.post(()->apply(result));}catch(Exception e){main.post(()->{service.status="Gerätewechsel: "+e.getMessage();service.publish();});}});}
 public void volume(String device,int value){Api.NETWORK.execute(()->{try{api.call("POST","/api/listening/devices/volume",Api.json("id",device,"volume",value));}catch(Exception e){main.post(()->{service.status="Lautstärke: "+e.getMessage();service.publish();});}});}
}
