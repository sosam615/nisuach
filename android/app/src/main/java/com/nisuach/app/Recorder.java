package com.nisuach.app;

import android.annotation.SuppressLint;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;

import java.io.ByteArrayOutputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/** 16 kHz mono 16-bit recording, kept in memory only. */
final class Recorder {
    private static final int RATE = 16000;
    private static final int MAX_BYTES = RATE * 2 * 300;   // 5 minutes

    private AudioRecord record;
    private Thread thread;
    private volatile boolean running;
    private final ByteArrayOutputStream pcm = new ByteArrayOutputStream();

    private boolean silent;

    boolean active() { return running; }

    /** Android hands a blocked app nothing but zeros. */
    boolean silent() { return silent; }

    /** false when the microphone could not be opened. The caller checks the permission first. */
    @SuppressLint("MissingPermission")
    boolean start() {
        if (running) return true;
        int min = AudioRecord.getMinBufferSize(RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
        record = new AudioRecord(MediaRecorder.AudioSource.VOICE_RECOGNITION, RATE, AudioFormat.CHANNEL_IN_MONO,
                AudioFormat.ENCODING_PCM_16BIT, Math.max(min, 8192));
        if (record.getState() != AudioRecord.STATE_INITIALIZED) { record.release(); record = null; return false; }
        pcm.reset();
        record.startRecording();
        running = true;
        AudioRecord r = record;
        thread = new Thread(() -> {
            byte[] buf = new byte[3200];
            while (running && pcm.size() < MAX_BYTES) {
                int n = r.read(buf, 0, buf.length);
                if (n > 0) pcm.write(buf, 0, n);
                else break;
            }
        });
        thread.start();
        return true;
    }

    /** The recording as a WAV file, or null when it is shorter than half a second. */
    byte[] stop() {
        if (!running) return null;
        running = false;
        try { thread.join(1000); } catch (InterruptedException ignored) { }
        record.stop();
        record.release();
        record = null;
        byte[] data = pcm.toByteArray();
        pcm.reset();
        if (data.length < RATE) return null;
        silent = true;
        for (int i = 0; silent && i < data.length; i++) silent = data[i] == 0 || data[i] == -1;
        ByteBuffer b = ByteBuffer.allocate(44 + data.length).order(ByteOrder.LITTLE_ENDIAN);
        b.put("RIFF".getBytes()).putInt(36 + data.length).put("WAVEfmt ".getBytes());
        b.putInt(16).putShort((short) 1).putShort((short) 1).putInt(RATE).putInt(RATE * 2).putShort((short) 2).putShort((short) 16);
        b.put("data".getBytes()).putInt(data.length).put(data);
        return b.array();
    }
}
