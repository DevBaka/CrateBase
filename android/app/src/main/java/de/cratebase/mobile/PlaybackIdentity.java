package de.cratebase.mobile;
import org.json.JSONObject;
import java.text.Normalizer;
import java.util.Locale;
public final class PlaybackIdentity {
 private PlaybackIdentity(){}
 private static String norm(String value){return Normalizer.normalize(value,Normalizer.Form.NFKC).trim().replaceAll("(?i)\\.(mp3|flac|wav|aiff?|m4a|aac|ogg|opus)$","").replaceAll("\\s+"," ").toLowerCase(Locale.ROOT);}
 public static boolean same(JSONObject a,JSONObject b){if(a==null||b==null)return false;if(a.optLong("id")>0&&a.optLong("id")==b.optLong("id"))return true;String hash=a.optString("contentHash","");if(!hash.isEmpty()&&hash.equalsIgnoreCase(b.optString("contentHash","")))return true;
  String artist=norm(a.optString("artist",a.optString("displayArtist"))),title=norm(a.optString("title",a.optString("displayTitle")));
  return !artist.isEmpty()&&!artist.equals("unbekannt")&&!artist.equals("unknown")&&!artist.equals("unknown artist")&&!title.isEmpty()&&artist.equals(norm(b.optString("artist",b.optString("displayArtist"))))&&title.equals(norm(b.optString("title",b.optString("displayTitle"))))&&a.optLong("durationMs")>0&&b.optLong("durationMs")>0&&Math.abs(a.optLong("durationMs")-b.optLong("durationMs"))<=2000;
 }
}
