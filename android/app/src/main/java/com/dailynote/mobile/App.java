package com.dailynote.mobile;

import android.app.Application;
import android.os.Process;

import java.io.File;
import java.io.FileOutputStream;
import java.io.PrintWriter;
import java.io.StringWriter;
import java.nio.charset.StandardCharsets;

/** 全局异常捕获：把崩溃堆栈写入 crash.log，便于定位机型兼容问题 */
public class App extends Application {
    @Override
    public void onCreate() {
        super.onCreate();
        Thread.setDefaultUncaughtExceptionHandler((thread, ex) -> {
            try {
                StringWriter sw = new StringWriter();
                ex.printStackTrace(new PrintWriter(sw));
                String text = "time=" + java.util.concurrent.TimeUnit.MILLISECONDS.toSeconds(System.currentTimeMillis())
                        + " thread=" + thread.getName() + "\n" + sw.toString();
                File f = new File(getFilesDir(), "crash.log");
                try (FileOutputStream os = new FileOutputStream(f, true)) {
                    os.write(text.getBytes(StandardCharsets.UTF_8));
                    os.write("\n----------------\n".getBytes(StandardCharsets.UTF_8));
                }
            } catch (Throwable ignored) {}
            Process.killProcess(Process.myPid());
            System.exit(10);
        });
    }
}
