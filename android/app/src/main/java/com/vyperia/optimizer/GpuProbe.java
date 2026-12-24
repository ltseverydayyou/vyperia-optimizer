package com.vyperia.optimizer;

import android.opengl.EGL14;
import android.opengl.EGLConfig;
import android.opengl.EGLContext;
import android.opengl.EGLDisplay;
import android.opengl.EGLSurface;
import android.opengl.GLES20;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;

/** Short offscreen GLES test. Measures completed rendering, not display refresh or game FPS. */
final class GpuProbe {
    static final int WIDTH=1280, HEIGHT=720;
    static final int SAMPLES=40;
    static final String WORKLOAD="gles2-pbuffer-720p-v1";
    private static final String VS="attribute vec2 p; void main(){ gl_Position=vec4(p,0.,1.); }";
    private static final String FS="precision mediump float; uniform float phase;"
            + "void main(){ vec2 p=gl_FragCoord.xy/vec2(1280.,720.);"
            + "float a=0.; vec2 q=p*4.;"
            + "for(int i=0;i<12;i++){ float k=float(i)+1.;"
            + "q=vec2(sin(q.y*k+phase),cos(q.x*k-phase)); a+=q.x*q.y; }"
            + "gl_FragColor=vec4(.5+.5*sin(a),.5+.5*cos(a+phase),.5+.5*sin(q.x+q.y),1.); }";
    static final class Result {
        final String vendor, renderer, version;
        final double medianMs, p95Ms;
        final int samples;
        Result(String vendor,String renderer,String version,double median,double p95,int samples) {
            this.vendor=vendor;this.renderer=renderer;this.version=version;
            medianMs=median;p95Ms=p95;this.samples=samples;
        }
    }
    static Result run(BenchmarkCore.Guard guard) throws Exception {
        guard.check();
        EGLDisplay display=EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY);
        if(display==null || display.equals(EGL14.EGL_NO_DISPLAY)) throw eglError("Display");
        boolean initialized=false, current=false;
        EGLContext context=EGL14.EGL_NO_CONTEXT;
        EGLSurface surface=EGL14.EGL_NO_SURFACE;
        int program=0, vertex=0, fragment=0;
        try {
            int[] versions=new int[2];
            if(!EGL14.eglInitialize(display,versions,0,versions,1)) throw eglError("Initialize");
            initialized=true;
            int[] configAttrs={EGL14.EGL_SURFACE_TYPE,EGL14.EGL_PBUFFER_BIT,
                    EGL14.EGL_RENDERABLE_TYPE,EGL14.EGL_OPENGL_ES2_BIT,EGL14.EGL_RED_SIZE,8,
                    EGL14.EGL_GREEN_SIZE,8,EGL14.EGL_BLUE_SIZE,8,EGL14.EGL_ALPHA_SIZE,8,EGL14.EGL_NONE};
            EGLConfig[] configurations=new EGLConfig[1];int[] count=new int[1];
            if(!EGL14.eglChooseConfig(display,configAttrs,0,configurations,0,1,count,0) || count[0]<1)
                throw eglError("Pbuffer config");
            context=EGL14.eglCreateContext(display,configurations[0],EGL14.EGL_NO_CONTEXT,
                    new int[]{EGL14.EGL_CONTEXT_CLIENT_VERSION,2,EGL14.EGL_NONE},0);
            if(context==null || context.equals(EGL14.EGL_NO_CONTEXT)) throw eglError("GLES context");
            surface=EGL14.eglCreatePbufferSurface(display,configurations[0],
                    new int[]{EGL14.EGL_WIDTH,WIDTH,EGL14.EGL_HEIGHT,HEIGHT,EGL14.EGL_NONE},0);
            if(surface==null || surface.equals(EGL14.EGL_NO_SURFACE)) throw eglError("Offscreen surface");
            if(!EGL14.eglMakeCurrent(display,surface,surface,context)) throw eglError("Make current");
            current=true;
            String vendor=GLES20.glGetString(GLES20.GL_VENDOR);
            String renderer=GLES20.glGetString(GLES20.GL_RENDERER);
            String version=GLES20.glGetString(GLES20.GL_VERSION);
            if(renderer==null || version==null) throw new IllegalStateException("Driver identity unavailable");
            vertex=shader(GLES20.GL_VERTEX_SHADER,VS);fragment=shader(GLES20.GL_FRAGMENT_SHADER,FS);
            program=GLES20.glCreateProgram();
            if(program==0) throw new IllegalStateException("Could not create shader program");
            GLES20.glAttachShader(program,vertex);GLES20.glAttachShader(program,fragment);GLES20.glLinkProgram(program);
            int[] good=new int[1];GLES20.glGetProgramiv(program,GLES20.GL_LINK_STATUS,good,0);
            if(good[0]!=GLES20.GL_TRUE) throw new IllegalStateException("Shader link: "+GLES20.glGetProgramInfoLog(program));
            GLES20.glUseProgram(program);
            int pos=GLES20.glGetAttribLocation(program,"p"), phase=GLES20.glGetUniformLocation(program,"phase");
            if(pos<0||phase<0) throw new IllegalStateException("Shader uniforms unavailable");
            FloatBuffer vertices=ByteBuffer.allocateDirect(6*4).order(ByteOrder.nativeOrder()).asFloatBuffer();
            vertices.put(new float[]{-1f,-1f,3f,-1f,-1f,3f}).position(0);
            GLES20.glViewport(0,0,WIDTH,HEIGHT);
            GLES20.glEnableVertexAttribArray(pos);
            GLES20.glVertexAttribPointer(pos,2,GLES20.GL_FLOAT,false,0,vertices);
            for(int i=0;i<5;i++){guard.check();draw(phase,i);}
            long deadline=System.nanoTime()+4_000_000_000L;
            double[] times=new double[SAMPLES];int measured=0;
            while(measured<SAMPLES && System.nanoTime()<deadline){
                guard.check();
                long start=System.nanoTime();
                draw(phase,measured+5);
                times[measured++]=(System.nanoTime()-start)/1e6;
            }
            ByteBuffer pixel=ByteBuffer.allocateDirect(4);
            GLES20.glReadPixels(WIDTH/2,HEIGHT/2,1,1,GLES20.GL_RGBA,GLES20.GL_UNSIGNED_BYTE,pixel);
            if(GLES20.glGetError()!=GLES20.GL_NO_ERROR || (pixel.get(3)&255)!=255)
                throw new IllegalStateException("Offscreen rendering verification failed");
            if(measured<8) throw new IllegalStateException("Rendering too slow for a stable sample");
            guard.check();
            return new Result(vendor==null?"Unknown":vendor,renderer,version,BenchmarkCore.percentile(times,measured,.5),BenchmarkCore.percentile(times,measured,.95),measured);
        } finally {
            if(current){
                if(program!=0)GLES20.glDeleteProgram(program);
                if(vertex!=0)GLES20.glDeleteShader(vertex);
                if(fragment!=0)GLES20.glDeleteShader(fragment);
                EGL14.eglMakeCurrent(display,EGL14.EGL_NO_SURFACE,EGL14.EGL_NO_SURFACE,EGL14.EGL_NO_CONTEXT);
            }
            if(surface!=null&&!surface.equals(EGL14.EGL_NO_SURFACE))EGL14.eglDestroySurface(display,surface);
            if(context!=null&&!context.equals(EGL14.EGL_NO_CONTEXT))EGL14.eglDestroyContext(display,context);
            if(initialized)EGL14.eglTerminate(display);
            EGL14.eglReleaseThread();
        }
    }
    private static void draw(int phase,int frame){
        GLES20.glUniform1f(phase,frame*.07f);GLES20.glDrawArrays(GLES20.GL_TRIANGLES,0,3);GLES20.glFinish();
        if(GLES20.glGetError()!=GLES20.GL_NO_ERROR)throw new IllegalStateException("OpenGL ES draw failed");
    }
    private static int shader(int type,String source){
        int id=GLES20.glCreateShader(type);
        if(id==0)throw new IllegalStateException("Could not create shader");
        GLES20.glShaderSource(id,source);GLES20.glCompileShader(id);
        int[] good=new int[1];GLES20.glGetShaderiv(id,GLES20.GL_COMPILE_STATUS,good,0);
        if(good[0]!=GLES20.GL_TRUE){
            String reason=GLES20.glGetShaderInfoLog(id);GLES20.glDeleteShader(id);
            throw new IllegalStateException("Shader compile: "+reason);
        }
        return id;
    }
    private static Exception eglError(String step){return new IllegalStateException(step+" failed, EGL error 0x"+Integer.toHexString(EGL14.eglGetError()));}
}
