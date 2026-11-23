package de.cratebase.mobile;
import android.content.Context;
import android.graphics.*;
import android.view.*;
import org.json.*;
/** Small RGB overview; seeking always targets the currently selected session. */
public final class WaveformView extends View {
    private final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);private JSONArray wave;private float progress;
    private java.util.function.DoubleConsumer seek;
    public WaveformView(Context context){super(context);setContentDescription("Waveform · zum Springen antippen");}
    public void setWave(JSONArray value){wave=value;invalidate();}
    public void setProgress(float value){progress=Math.max(0,Math.min(1,value));invalidate();}
    public void onSeek(java.util.function.DoubleConsumer action){seek=action;}
    @Override protected void onDraw(Canvas canvas){super.onDraw(canvas);canvas.drawColor(Color.rgb(11,16,20));if(wave!=null){int[] colors={Color.rgb(195,80,98),Color.rgb(92,178,100),Color.rgb(90,147,210)};for(int band=0;band<3;band++){paint.setColor(colors[band]);paint.setStrokeWidth(Math.max(1,getWidth()/(float)Math.max(1,wave.length())));for(int i=0;i<wave.length();i++){JSONArray c=wave.optJSONArray(i);float peak=c==null?0:(float)c.optDouble(band,0);float x=i*getWidth()/(float)Math.max(1,wave.length()),h=Math.min(1,peak)*getHeight()*.48f;canvas.drawLine(x,getHeight()/2f-h,x,getHeight()/2f+h,paint);}}}else{paint.setColor(Color.GRAY);paint.setTextSize(28);canvas.drawText("Waveform wird geladen …",12,getHeight()/2f,paint);}paint.setColor(Color.WHITE);paint.setStrokeWidth(2);canvas.drawLine(progress*getWidth(),0,progress*getWidth(),getHeight(),paint);}
    @Override public boolean onTouchEvent(MotionEvent event){if(event.getAction()==MotionEvent.ACTION_UP){performClick();if(seek!=null)seek.accept(Math.max(0,Math.min(1,event.getX()/Math.max(1,getWidth()))));return true;}return true;}
    @Override public boolean performClick(){super.performClick();return true;}
}
