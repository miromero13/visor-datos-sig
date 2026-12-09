# Reglas de R8 del release de Alerta Cruceña (T32). Las bibliotecas traen las suyas como consumer rules:
# - alerta-core (UniFFI + JNA): engine/bindings/android/alerta-core-android/consumer-rules.pro conserva com.sun.jna.**,
#   lo que implementa JNA y com.visordatossig.alerta.core.** (los bindings se resuelven por reflexión).
# - Retrofit, OkHttp, kotlinx.serialization, Room, Hilt/Dagger, WorkManager, MapLibre, Tink, Credential Manager y
#   firebase-messaging (solo con app/google-services.json).
# Acá va solo lo que esas reglas no cubren. Verificado en el emulador con la compilación «minified» (README).

# Trazas de errores legibles con el mapping.txt de cada versión (se guarda junto al AAB, nunca en Git).
-keepattributes SourceFile,LineNumberTable
-renamesourcefileattribute SourceFile

# Retrofit lee los tipos genéricos de las firmas (Response<Envelope<T>>) en tiempo de ejecución.
-keepattributes Signature, InnerClasses, EnclosingMethod, RuntimeVisibleAnnotations, RuntimeVisibleParameterAnnotations, AnnotationDefault

# kotlinx.serialization: el convertidor de Retrofit busca el serializador del tipo por reflexión
# (Companion.serializer()); también para las clases genéricas (Envelope<T>, ItemsData<T>) y los objetos serializables.
-if @kotlinx.serialization.Serializable class com.visordatossig.alerta.**
-keepclassmembers class <1> {
    static <1>$Companion Companion;
}
-if @kotlinx.serialization.Serializable class com.visordatossig.alerta.** {
    static **$* *;
}
-keepclassmembers class <2>$<3> {
    kotlinx.serialization.KSerializer serializer(...);
}
-if @kotlinx.serialization.Serializable class com.visordatossig.alerta.**
-keepclassmembers class <1>$Companion {
    kotlinx.serialization.KSerializer serializer(...);
}
-keepclassmembers @kotlinx.serialization.Serializable class com.visordatossig.alerta.** {
    *** Companion;
    kotlinx.serialization.KSerializer serializer(...);
}

# Credential Manager con Google (Inicio con Google): el proveedor de Play Services se carga por reflexión
# (regla recomendada por androidx.credentials).
-if class androidx.credentials.CredentialManager
-keep class androidx.credentials.playservices.** {
  *;
}

# Anotaciones solo de compilación que Tink y otras bibliotecas referencian y no están en el classpath de Android.
-dontwarn com.google.errorprone.annotations.**
-dontwarn javax.annotation.**
-dontwarn org.conscrypt.**
-dontwarn org.bouncycastle.**
-dontwarn org.openjsse.**
# JNA de escritorio referencia AWT; en Android no existe (alerta-core-android también lo declara).
-dontwarn java.awt.**
