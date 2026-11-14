package com.vyperia.optimizer;

interface IOptimizerShell {
    String appState(String pkg, String state) = 0;
    boolean cacheAvailable() = 1;
    String clearCache(String pkg) = 2;
    String setOption(String id, String value) = 3;
    String readOption(String id) = 4;
    String deviceInfo() = 5;
    String gameModes(String pkg) = 6;
    String appAction(String pkg, String action) = 7;
    void destroy() = 16777114;
}
