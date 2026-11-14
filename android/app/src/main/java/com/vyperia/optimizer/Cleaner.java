package com.vyperia.optimizer;

import android.os.Build;
import android.system.Os;
import android.system.OsConstants;
import android.system.StructStat;
import java.io.File;
import java.io.FileDescriptor;
import java.io.FileInputStream;
import java.io.IOException;
import java.security.MessageDigest;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

final class Cleaner {
    static final int LIMIT = 1500;
    static final long BIG = 10L * 1024 * 1024;
    private static final long HASH_LIMIT = 1L << 30;

    static Scan inspect(File root, long minimum) throws Exception {
        String path = root.getAbsolutePath();
        if (!root.exists()) return new Scan();
        if (!inside(root, root.getCanonicalPath())) throw new IOException("The folder is not available.");
        if (!OsConstants.S_ISDIR(Os.lstat(path).st_mode)) throw new IOException("The selected folder is not a regular directory.");
        Scan scan = new Scan();
        ArrayDeque<File> pending = new ArrayDeque<>();
        pending.add(root);
        int visited = 0;
        while (!pending.isEmpty()) {
            File next = pending.removeFirst();
            File[] entries = next.listFiles();
            if (entries == null) { scan.skipped++; continue; }
            for (File entry : entries) {
                if (++visited > 15000 || scan.files.size() >= LIMIT) {
                    scan.limited = true;
                    pending.clear();
                    break;
                }
                try {
                    StructStat info = Os.lstat(entry.getAbsolutePath());
                    if (!inside(entry, path) || !entry.getAbsolutePath().equals(entry.getCanonicalPath())) continue;
                    if (OsConstants.S_ISDIR(info.st_mode)) pending.add(entry);
                    if (OsConstants.S_ISREG(info.st_mode) && info.st_size >= minimum)
                        scan.files.add(new Entry(entry, info, entry.getAbsolutePath().substring(path.length() + 1)));
                } catch (Exception e) { scan.skipped++; }
            }
        }
        scan.files.sort(Comparator.comparingLong((Entry row) -> row.size).reversed().thenComparing(row -> row.rel));
        return scan;
    }

    static Scan duplicates(File root) throws Exception {
        Scan scan = inspect(root, 1);
        Map<Long, Integer> sizes = new HashMap<>();
        for (Entry row : scan.files) sizes.merge(row.size, 1, Integer::sum);
        scan.files.sort(Comparator.comparing(row -> row.rel));
        Map<String, Entry> originals = new HashMap<>();
        List<Entry> found = new ArrayList<>();
        MessageDigest digest = MessageDigest.getInstance("SHA-256");
        byte[] buffer = new byte[64 * 1024];
        long remaining = HASH_LIMIT;
        for (Entry row : scan.files) {
            if (sizes.get(row.size) < 2) continue;
            if (row.size > remaining) { scan.limited = true; continue; }
            remaining -= row.size;
            try {
                String key = hash(row, digest, buffer);
                Entry first = originals.putIfAbsent(key, row);
                if (first != null && (first.ino != row.ino || first.device != row.device)) {
                    row.keep = first;
                    found.add(row);
                }
            } catch (Exception e) { scan.skipped++; }
        }
        scan.files.clear();
        scan.files.addAll(found);
        scan.files.sort(Comparator.comparingLong((Entry row) -> row.size).reversed().thenComparing(row -> row.rel));
        return scan;
    }

    private static String hash(Entry row, MessageDigest digest, byte[] buffer) throws Exception {
        String path = row.file.getAbsolutePath();
        if (!path.equals(row.file.getCanonicalPath())) throw new IOException("File location changed.");
        int flags = OsConstants.O_RDONLY | OsConstants.O_NOFOLLOW | OsConstants.O_CLOEXEC | OsConstants.O_NONBLOCK;
        FileDescriptor fd = Os.open(path, flags, 0);
        try (FileInputStream stream = new FileInputStream(fd)) {
            if (!sameFile(row, Os.fstat(fd))) throw new IOException("File changed before hashing.");
            digest.reset();
            long remaining = row.size;
            while (remaining > 0) {
                int count = stream.read(buffer, 0, (int) Math.min(remaining, buffer.length));
                if (count < 0) throw new IOException("File changed during hashing.");
                digest.update(buffer, 0, count);
                remaining -= count;
            }
            if (!sameFile(row, Os.fstat(fd))) throw new IOException("File changed during hashing.");
            return row.size + ":" + android.util.Base64.encodeToString(digest.digest(), android.util.Base64.NO_WRAP);
        } finally {
            if (fd.valid()) Os.close(fd);
        }
    }

    static Result delete(File root, List<Entry> chosen) throws Exception {
        Result result = new Result();
        String path = root.getAbsolutePath();
        if (!inside(root, root.getCanonicalPath()) || !OsConstants.S_ISDIR(Os.lstat(path).st_mode))
            throw new IOException("The reviewed folder changed.");
        for (Entry row : chosen) {
            try {
                if ((row.keep == null || stillPresent(path, row.keep)) && stillPresent(path, row) && row.file.delete()) {
                    result.count++;
                    result.bytes += row.size;
                } else result.skipped++;
            } catch (Exception e) { result.skipped++; }
        }
        return result;
    }
    private static boolean stillPresent(String folder, Entry row) throws Exception {
        String path = row.file.getAbsolutePath();
        return inside(row.file, folder) && path.equals(row.file.getCanonicalPath()) && sameFile(row, Os.lstat(path));
    }
    private static boolean sameFile(Entry row, StructStat now) {
        return OsConstants.S_ISREG(now.st_mode) && now.st_size == row.size && now.st_mtime == row.changed
                && mtimeNano(now) == row.nanos && now.st_ino == row.ino && now.st_dev == row.device;
    }
    private static long mtimeNano(StructStat stat) {
        return Build.VERSION.SDK_INT >= 27 ? stat.st_mtim.tv_nsec : 0;
    }
    private static boolean inside(File file, String root) {
        String path = file.getAbsolutePath();
        return path.equals(root) || path.startsWith(root + File.separator);
    }
    static final class Entry {
        final File file;
        final String rel;
        final long size, changed, nanos, ino, device;
        Entry keep;
        Entry(File file, StructStat stats, String rel) {
            this.file = file; this.rel = rel; size = stats.st_size; changed = stats.st_mtime;
            nanos = mtimeNano(stats); ino = stats.st_ino; device = stats.st_dev;
        }
    }
    static final class Scan {
        final List<Entry> files = new ArrayList<>();
        int skipped;
        boolean limited;
    }
    static final class Result {
        int count, skipped;
        long bytes;
    }
}
