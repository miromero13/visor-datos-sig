# JNA y los bindings de UniFFI se resuelven por reflexión: no ofuscarlos.
-keep class com.sun.jna.** { *; }
-keep class * implements com.sun.jna.** { *; }
-keep class com.visordatossig.alerta.core.** { *; }
-dontwarn java.awt.**
