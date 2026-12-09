# Solo para el tipo de compilación «minified» (pruebas del dispositivo sobre el código con R8; nunca se publica).
# Las pruebas llaman directo a clases de la app que R8 quita, achica o fusiona en release porque la app no las usa de esa
# forma (constructores, DAO, composables). Se conservan los miembros públicos de los paquetes que tocan las pruebas;
# el resto de la app (network/, ui/ de los modos, di/, push/…) y todas las bibliotecas (JNA/UniFFI, Room, Retrofit,
# kotlinx.serialization, Tink, MapLibre, Hilt, WorkManager) quedan minificadas como en release, que es lo que se prueba.

# V39 en el dispositivo (OfflineRouteOnDeviceTest y src/sharedTest/V39Cases).
-keep class com.visordatossig.alerta.offline.** { public *; }
-keep class com.visordatossig.alerta.route.** { public *; }

# Colas en Room (PendingReportDaoTest, PendingExecutionDaoTest) y aviso de seguridad (SafetyNoticeCardTest).
-keep class com.visordatossig.alerta.report.** { public *; }
-keep class com.visordatossig.alerta.cuadrilla.** { public *; }
-keep class com.visordatossig.alerta.ui.report.ReportScreenKt { public *; }
-keep class com.visordatossig.alerta.ui.theme.** { public *; }
-keep class com.visordatossig.alerta.network.NumeroEmergencia { public *; }

# Humo del release (ReleaseBuildSmokeTest): sesión cifrada con Tink y una respuesta de la API por Retrofit +
# kotlinx.serialization. Solo los puntos de entrada: CuentasApi queda como en release (reglas de Retrofit) y los DTO
# conservan sus getters, no su serializador (eso lo cubre proguard-rules.pro, igual que en release).
-keep class com.visordatossig.alerta.session.** { public *; }
-keep class com.visordatossig.alerta.network.ApiFactoryKt { public *; }
-keepclassmembers class com.visordatossig.alerta.network.Envelope { public *** get*(); }
-keepclassmembers class com.visordatossig.alerta.network.CuentaData { public *** get*(); }
-keepclassmembers class com.visordatossig.alerta.network.Cuenta { public *** get*(); }

# Humo de MapLibre (ReleaseBuildSmokeTest): el composable del mapa y sus tipos.
-keep class com.visordatossig.alerta.map.** { public *; }

# Bibliotecas que comparten la app y el APK de prueba: el APK de prueba no las trae, usa las de la app (renombradas con
# el mapping), así que los miembros que solo llama la prueba (Intrinsics de Kotlin, la API de Compose que usa
# compose-ui-test, Room.inMemoryDatabaseBuilder, OkHttp/Retrofit del humo, androidx.tracing del runner) tienen que seguir
# ahí. La lista es la intersección de minifiedRuntimeClasspath y minifiedAndroidTestRuntimeClasspath. Sin esto la
# instrumentación se cae antes de empezar (NoSuchMethodError en kotlin.jvm.internal). JNA/UniFFI, Tink, MapLibre, Hilt,
# WorkManager y Credential Manager no se tocan: siguen minificados como en release.
-keep class kotlin.** { *; }
-keep class kotlinx.coroutines.** { *; }
-keep class kotlinx.serialization.** { *; }
-keep class org.jetbrains.annotations.** { *; }
-keep class com.google.common.** { *; }
-keep class javax.inject.** { *; }
-keep class androidx.activity.** { *; }
-keep class androidx.arch.core.** { *; }
-keep class androidx.autofill.** { *; }
-keep class androidx.collection.** { *; }
-keep class androidx.compose.** { *; }
-keep class androidx.concurrent.** { *; }
-keep class androidx.core.** { *; }
-keep class androidx.customview.** { *; }
-keep class androidx.emoji2.** { *; }
-keep class androidx.graphics.** { *; }
-keep class androidx.interpolator.** { *; }
-keep class androidx.lifecycle.** { *; }
-keep class androidx.profileinstaller.** { *; }
-keep class androidx.savedstate.** { *; }
-keep class androidx.startup.** { *; }
-keep class androidx.tracing.** { *; }
-keep class androidx.versionedparcelable.** { *; }
-keep class androidx.room.** { *; }
-keep class androidx.sqlite.** { *; }
-keep class okhttp3.** { *; }
-keep class okio.** { *; }
-keep class retrofit2.** { *; }
