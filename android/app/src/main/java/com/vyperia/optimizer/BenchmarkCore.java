package com.vyperia.optimizer;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.Random;

/** Bounded, local microbenchmarks. No special permissions or system changes. */
final class BenchmarkCore {
    static final int MIB = 1024 * 1024;
    private static volatile int sink;
    interface Guard { void check() throws Exception; }
    static final class Result {
        final double hash, copy, write;
        Result(double hash, double copy, double write) {
            this.hash = hash; this.copy = copy; this.write = write;
        }
    }
    static Result run(File dir, Guard guard) throws Exception {
        if (!dir.isDirectory() || dir.getUsableSpace() < 128L * MIB)
            throw new IOException("At least 128 MiB of free internal storage is needed.");
        guard.check();
        byte[] source = new byte[8 * MIB], dest = new byte[source.length];
        new Random(0x56A9L).nextBytes(source);
        MessageDigest sha = MessageDigest.getInstance("SHA-256");
        hash(sha, source, 2);
        copy(source, dest, 4);
        double[] hashes = new double[3], copies = new double[3], writes = new double[3];
        for (int i = 0; i < 3; i++) {
            guard.check();
            hashes[i] = hash(sha, source, 8);
            guard.check();
            copies[i] = copy(source, dest, 64);
            guard.check();
            writes[i] = write(dir, source);
        }
        guard.check();
        return new Result(median(hashes), median(copies), median(writes));
    }
    static double median(double[] sample) {
        double[] sorted = sample.clone();
        Arrays.sort(sorted);
        return sorted[sorted.length / 2];
    }
    static double percentile(double[] values,int count,double p) {
        if(count <= 0 || count>values.length || p<0 || p>1) throw new IllegalArgumentException("Invalid samples");
        double[] a=Arrays.copyOf(values,count);Arrays.sort(a);
        return a[Math.max(0,Math.min(count-1,(int)Math.ceil(p*count)-1))];
    }
    private static double rate(long bytes, long nanos) {
        return bytes / (double) MIB / (Math.max(1L, nanos) / 1e9);
    }
    private static double hash(MessageDigest sha, byte[] input, int rounds) {
        long start = System.nanoTime();
        for (int i = 0; i < rounds; i++) {
            sha.update(input);
            byte[] digest = sha.digest();
            sink ^= digest[i & 31];
        }
        return rate((long) input.length * rounds, System.nanoTime() - start);
    }
    private static double copy(byte[] src, byte[] dest, int rounds) {
        long start = System.nanoTime();
        for (int i = 0; i < rounds; i++) {
            System.arraycopy(src, 0, dest, 0, src.length);
            sink ^= dest[(i * 177013) & (dest.length - 1)];
        }
        return rate((long) src.length * rounds, System.nanoTime() - start);
    }
    private static double write(File dir, byte[] data) throws IOException {
        File tmp = File.createTempFile("vyperia-bench-", ".tmp", dir);
        long start = System.nanoTime();
        try {
            try (FileOutputStream stream = new FileOutputStream(tmp)) {
                stream.write(data);
                stream.write(data);
                stream.flush();
                stream.getFD().sync();
            }
            return rate(2L * data.length, System.nanoTime() - start);
        } finally {
            if (!tmp.delete() && tmp.exists()) throw new IOException("Could not remove benchmark's temporary file.");
        }
    }
}
