package com.labi.questwebcast;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.graphics.Bitmap;
import android.graphics.PixelFormat;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioPlaybackCaptureConfiguration;
import android.media.AudioRecord;
import android.media.Image;
import android.media.ImageReader;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.IBinder;
import android.os.SystemClock;
import android.util.Log;
import android.util.DisplayMetrics;
import android.view.Surface;

import java.io.BufferedInputStream;
import java.io.BufferedOutputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.ByteBuffer;
import java.util.ArrayDeque;
import java.util.Arrays;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.SynchronousQueue;
import java.util.concurrent.ThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicLong;

public final class CastService extends Service {
    private static final String TAG = "QuestWebCast";
    static final String EXTRA_RESULT_CODE = "result_code";
    static final String EXTRA_RESULT_DATA = "result_data";
    private static final int PORT = 27184;
    private static final int WIDTH = 1280;
    private static final int HEIGHT = 720;
    private static final int FRAME_INTERVAL_MS = 42;
    private static final int AUDIO_SAMPLE_RATE = 48_000;
    private static final int AUDIO_CHANNELS = 2;
    private static final int MAX_QUEUED_AUDIO_CHUNKS = 180;
    private static final String CHANNEL_ID = "quest_web_cast";
    private static final int NOTIFICATION_ID = 27184;

    private final Object frameLock = new Object();
    private final AtomicLong frameNumber = new AtomicLong();
    private final Object audioLock = new Object();
    private final ArrayDeque<AudioFrame> audioFrames = new ArrayDeque<>();
    private final Set<Socket> clients = ConcurrentHashMap.newKeySet();
    private final ThreadPoolExecutor webClients = new ThreadPoolExecutor(
            0, 10, 30, TimeUnit.SECONDS, new SynchronousQueue<>());
    private volatile boolean running;
    private volatile byte[] latestFrame;
    private volatile boolean audioRunning;
    private long audioNumber;
    private long lastEncodedAt;
    private MediaProjection projection;
    private ImageReader reader;
    private VirtualDisplay display;
    private HandlerThread imageThread;
    private volatile ServerSocket server;
    private Thread webThread;
    private AudioRecord audioRecord;
    private Thread audioThread;

    private static final class AudioFrame {
        final long number;
        final byte[] data;

        AudioFrame(long number, byte[] data) {
            this.number = number;
            this.data = data;
        }
    }

    @Override
    @SuppressWarnings("deprecation")
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (running || intent == null) return START_NOT_STICKY;
        startAsForeground();
        int resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, 0);
        Intent resultData = intent.getParcelableExtra(EXTRA_RESULT_DATA);
        MediaProjectionManager manager = (MediaProjectionManager) getSystemService(Context.MEDIA_PROJECTION_SERVICE);
        projection = manager.getMediaProjection(resultCode, resultData);
        if (projection == null) {
            stopSelf();
            return START_NOT_STICKY;
        }
        projection.registerCallback(new MediaProjection.Callback() {
            @Override public void onStop() { stopSelf(); }
        }, null);

        imageThread = new HandlerThread("quest-web-cast-images");
        imageThread.start();
        reader = ImageReader.newInstance(WIDTH, HEIGHT, PixelFormat.RGBA_8888, 2);
        reader.setOnImageAvailableListener(this::onImage, new Handler(imageThread.getLooper()));
        // The VirtualDisplay can publish its first (and, on a still scene, only)
        // image as soon as it is created.  Be ready to retain that image first.
        running = true;
        DisplayMetrics metrics = getResources().getDisplayMetrics();
        display = projection.createVirtualDisplay(
                "QuestWebCast", WIDTH, HEIGHT, metrics.densityDpi,
                DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                reader.getSurface(), null, null);
        startAudioCapture();
        webThread = new Thread(this::runWebServer, "quest-web-cast-web");
        webThread.start();
        return START_NOT_STICKY;
    }

    private void onImage(ImageReader source) {
        if (!running) return;
        Image image = null;
        try {
            image = source.acquireLatestImage();
            if (image == null) return;
            long now = SystemClock.elapsedRealtime();
            if (latestFrame != null && now - lastEncodedAt < FRAME_INTERVAL_MS) return;
            lastEncodedAt = now;
            Image.Plane plane = image.getPlanes()[0];
            ByteBuffer input = plane.getBuffer();
            int rowStride = plane.getRowStride();
            int pixelStride = plane.getPixelStride();
            Bitmap bitmap = Bitmap.createBitmap(WIDTH + (rowStride - pixelStride * WIDTH) / pixelStride, HEIGHT, Bitmap.Config.ARGB_8888);
            bitmap.copyPixelsFromBuffer(input);
            Bitmap cropped = Bitmap.createBitmap(bitmap, 0, 0, WIDTH, HEIGHT);
            ByteArrayOutputStream encoded = new ByteArrayOutputStream(160 * 1024);
            cropped.compress(Bitmap.CompressFormat.JPEG, 76, encoded);
            cropped.recycle();
            bitmap.recycle();
            synchronized (frameLock) {
                latestFrame = encoded.toByteArray();
                frameNumber.incrementAndGet();
                frameLock.notifyAll();
            }
        } catch (RuntimeException exception) {
            Log.e(TAG, "No se pudo convertir un fotograma de la captura", exception);
        } finally {
            if (image != null) image.close();
        }
    }

    private void startAudioCapture() {
        if (checkSelfPermission(android.Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            Log.w(TAG, "El permiso RECORD_AUDIO no fue concedido; se transmitirá solo video.");
            return;
        }
        try {
            AudioFormat format = new AudioFormat.Builder()
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                    .setSampleRate(AUDIO_SAMPLE_RATE)
                    .setChannelMask(AudioFormat.CHANNEL_IN_STEREO)
                    .build();
            int minimum = AudioRecord.getMinBufferSize(
                    AUDIO_SAMPLE_RATE, AudioFormat.CHANNEL_IN_STEREO, AudioFormat.ENCODING_PCM_16BIT);
            if (minimum <= 0) {
                throw new IllegalStateException("El Quest no informó un búfer de audio compatible.");
            }
            AudioPlaybackCaptureConfiguration configuration = new AudioPlaybackCaptureConfiguration.Builder(projection)
                    .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
                    .addMatchingUsage(AudioAttributes.USAGE_GAME)
                    .build();
            audioRecord = new AudioRecord.Builder()
                    .setAudioFormat(format)
                    .setBufferSizeInBytes(Math.max(minimum * 2, 16_384))
                    .setAudioPlaybackCaptureConfig(configuration)
                    .build();
            audioRecord.startRecording();
            if (audioRecord.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING) {
                throw new IllegalStateException("No se pudo iniciar la captura del audio de reproducción.");
            }
            audioRunning = true;
            audioThread = new Thread(this::readAudio, "quest-web-cast-audio");
            audioThread.start();
        } catch (RuntimeException exception) {
            Log.e(TAG, "No se pudo iniciar la captura de audio", exception);
            stopAudioCapture();
        }
    }

    private void readAudio() {
        byte[] buffer = new byte[8_192];
        while (running && audioRunning) {
            AudioRecord source = audioRecord;
            if (source == null) return;
            int read = source.read(buffer, 0, buffer.length, AudioRecord.READ_BLOCKING);
            if (read > 0) {
                byte[] chunk = Arrays.copyOf(buffer, read - (read % (AUDIO_CHANNELS * 2)));
                if (chunk.length > 0) publishAudio(chunk);
            } else if (read < 0) {
                Log.w(TAG, "La captura de audio devolvió " + read);
                audioRunning = false;
                synchronized (audioLock) { audioLock.notifyAll(); }
                return;
            }
        }
    }

    private void publishAudio(byte[] chunk) {
        synchronized (audioLock) {
            audioFrames.addLast(new AudioFrame(++audioNumber, chunk));
            while (audioFrames.size() > MAX_QUEUED_AUDIO_CHUNKS) audioFrames.removeFirst();
            audioLock.notifyAll();
        }
    }

    private void stopAudioCapture() {
        audioRunning = false;
        synchronized (audioLock) { audioLock.notifyAll(); }
        AudioRecord active = audioRecord;
        audioRecord = null;
        if (active != null) {
            try { active.stop(); } catch (IllegalStateException ignored) { }
            active.release();
        }
    }

    private void runWebServer() {
        try (ServerSocket listener = new ServerSocket(PORT, 12, InetAddress.getByName("127.0.0.1"))) {
            server = listener;
            while (running) {
                Socket client = listener.accept();
                clients.add(client);
                try {
                    webClients.execute(() -> serveClient(client));
                } catch (RejectedExecutionException ignored) {
                    clients.remove(client);
                    client.close();
                }
            }
        } catch (IOException exception) {
            if (running) {
                Log.e(TAG, "No se pudo mantener el servidor USB", exception);
                stopSelf();
            }
        }
    }

    private void serveClient(Socket accepted) {
        try (Socket client = accepted) {
            if (!running) return;
            client.setTcpNoDelay(true);
            client.setSoTimeout(3000);
            handle(client);
        } catch (IOException ignored) {
            // A disconnected viewer must not interrupt the other clients.
        } finally {
            clients.remove(accepted);
        }
    }

    private void handle(Socket client) throws IOException {
        BufferedInputStream input = new BufferedInputStream(client.getInputStream());
        String request = readRequestLine(input);
        if (request == null) return;
        for (int headers = 0; readRequestLine(input) != null; headers++) {
            if (headers == 63) return;
        }
        BufferedOutputStream output = new BufferedOutputStream(client.getOutputStream());
        if (request.startsWith("GET /audio.pcm ")) {
            handleAudio(client, output);
            return;
        }
        if (request.startsWith("GET /mjpeg")) {
            output.write(("HTTP/1.1 200 OK\r\n"
                    + "Cache-Control: no-store\r\n"
                    + "Connection: close\r\n"
                    + "Content-Type: multipart/x-mixed-replace; boundary=questframe\r\n\r\n").getBytes());
            output.flush();
            long sent = -1;
            while (running && !client.isClosed()) {
                byte[] frame;
                long next;
                synchronized (frameLock) {
                    while (running && (latestFrame == null || frameNumber.get() == sent)) {
                        try { frameLock.wait(750); } catch (InterruptedException ignored) { Thread.currentThread().interrupt(); return; }
                    }
                    if (!running) break;
                    frame = latestFrame;
                    next = frameNumber.get();
                }
                if (frame == null) continue;
                output.write(("--questframe\r\nContent-Type: image/jpeg\r\nContent-Length: " + frame.length + "\r\n\r\n").getBytes());
                output.write(frame);
                output.write("\r\n".getBytes());
                output.flush();
                sent = next;
            }
            return;
        }

        byte[] page = ("<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>"
                + "<title>Quest Web Cast</title><style>body{margin:0;background:#09111d;color:#edf3ff;font-family:system-ui,sans-serif;display:grid;min-height:100vh;place-items:center}.wrap{width:min(1100px,95vw)}h1{font-size:1.3rem;margin:0 0 .3rem}.state{color:#8fc8ff;margin:0 0 1rem}.view{position:relative;background:#000;border:1px solid #21344e;border-radius:14px;overflow:hidden;aspect-ratio:16/9;display:grid;place-items:center}.view img{width:100%;height:100%;object-fit:contain}.fullscreen{position:absolute;right:12px;top:12px;width:42px;height:42px;border:1px solid #6f8eaf;border-radius:10px;background:#10263dcc;color:#fff;font-size:22px;line-height:1;cursor:pointer}.fullscreen:hover{background:#1a4268}.view:fullscreen{width:100vw;height:100vh;border:0;border-radius:0;aspect-ratio:auto}.view:fullscreen .fullscreen{right:22px;top:22px}</style></head><body><main class='wrap'><h1>Quest Web Cast</h1><p class='state'>Vista por USB · audio reproducido automáticamente en el PC</p><div class='view' id='view'><img id='video' src='/mjpeg' alt='Vista en vivo del Quest'><button class='fullscreen' id='fullscreen' type='button' title='Pantalla completa' aria-label='Pantalla completa'>⛶</button></div></main><script>const view=document.getElementById('view'),full=document.getElementById('fullscreen'),video=document.getElementById('video');full.onclick=()=>document.fullscreenElement?document.exitFullscreen():view.requestFullscreen();document.onfullscreenchange=()=>full.textContent=document.fullscreenElement?'×':'⛶';video.onerror=()=>setTimeout(()=>video.src='/mjpeg?retry='+Date.now(),750);</script></body></html>").getBytes();
        output.write(("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + page.length + "\r\nConnection: close\r\n\r\n").getBytes());
        output.write(page);
        output.flush();
    }

    private void handleAudio(Socket client, BufferedOutputStream output) throws IOException {
        if (!audioRunning) {
            output.write("HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".getBytes());
            output.flush();
            return;
        }
        output.write(("HTTP/1.1 200 OK\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n"
                + "Transfer-Encoding: chunked\r\n"
                + "Content-Type: audio/L16;rate=" + AUDIO_SAMPLE_RATE + ";channels=" + AUDIO_CHANNELS + "\r\n\r\n").getBytes());
        output.flush();
        long sent = -1;
        while (running && audioRunning && !client.isClosed()) {
            AudioFrame next = null;
            synchronized (audioLock) {
                while (running && audioRunning
                        && (audioFrames.isEmpty() || audioFrames.peekLast().number <= sent)) {
                    try { audioLock.wait(750); } catch (InterruptedException ignored) { Thread.currentThread().interrupt(); return; }
                }
                if (!running || !audioRunning) break;
                AudioFrame first = audioFrames.peekFirst();
                if (sent < first.number - 1) sent = first.number - 1;
                for (AudioFrame frame : audioFrames) {
                    if (frame.number > sent) {
                        next = frame;
                        break;
                    }
                }
            }
            if (next == null) continue;
            output.write(Integer.toHexString(next.data.length).getBytes());
            output.write("\r\n".getBytes());
            output.write(next.data);
            output.write("\r\n".getBytes());
            output.flush();
            sent = next.number;
        }
        output.write("0\r\n\r\n".getBytes());
        output.flush();
    }

    private static String readRequestLine(BufferedInputStream input) throws IOException {
        StringBuilder value = new StringBuilder();
        int read;
        while ((read = input.read()) != -1 && read != '\n' && value.length() < 4096) {
            if (read != '\r') value.append((char) read);
        }
        return value.length() == 0 ? null : value.toString();
    }

    private void startAsForeground() {
        NotificationManager manager = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            manager.createNotificationChannel(new NotificationChannel(CHANNEL_ID, "Quest Web Cast", NotificationManager.IMPORTANCE_LOW));
        }
        Notification notification = new Notification.Builder(this, CHANNEL_ID)
                .setSmallIcon(android.R.drawable.presence_video_online)
                .setContentTitle("Quest Web Cast activo")
                .setContentText("La vista se comparte al navegador por USB")
                .setOngoing(true)
                .build();
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            startForeground(NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
        } else {
            startForeground(NOTIFICATION_ID, notification);
        }
    }

    @Override
    public void onDestroy() {
        running = false;
        synchronized (frameLock) { frameLock.notifyAll(); }
        stopAudioCapture();
        if (server != null) try { server.close(); } catch (IOException ignored) { }
        for (Socket client : clients) try { client.close(); } catch (IOException ignored) { }
        webClients.shutdownNow();
        if (display != null) display.release();
        if (reader != null) reader.close();
        if (projection != null) {
            MediaProjection active = projection;
            projection = null;
            active.stop();
        }
        if (imageThread != null) imageThread.quitSafely();
        super.onDestroy();
    }

    @Override public IBinder onBind(Intent intent) { return null; }
}
