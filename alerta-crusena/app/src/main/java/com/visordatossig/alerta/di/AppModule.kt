package com.visordatossig.alerta.di

import android.content.Context
import com.visordatossig.alerta.BuildConfig
import com.visordatossig.alerta.auth.AuthRepository
import com.visordatossig.alerta.auth.CredentialManagerGoogleIdTokenProvider
import com.visordatossig.alerta.auth.GoogleIdTokenProvider
import com.visordatossig.alerta.config.AppConfig
import com.visordatossig.alerta.cuadrilla.CuadrillaRepository
import com.visordatossig.alerta.cuadrilla.ExecutionSender
import com.visordatossig.alerta.cuadrilla.PendingExecutionDao
import com.visordatossig.alerta.cuadrilla.WorkManagerExecutionScheduler
import com.visordatossig.alerta.network.AlertaAuthApi
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.AuthInterceptor
import com.visordatossig.alerta.network.CuadrillasApi
import com.visordatossig.alerta.network.IncidentesApi
import com.visordatossig.alerta.network.MapServerApi
import com.visordatossig.alerta.location.FusedLocationProvider
import com.visordatossig.alerta.location.LocationProvider
import com.visordatossig.alerta.map.PublicIncidentsRepository
import com.visordatossig.alerta.map.ArchivoEstiloDisco
import com.visordatossig.alerta.map.EstiloMapaRepository
import com.visordatossig.alerta.map.OkHttpEstiloRed
import com.visordatossig.alerta.report.AlertaDatabase
import com.visordatossig.alerta.report.CatalogRepository
import com.visordatossig.alerta.report.PendingReportDao
import com.visordatossig.alerta.report.PhotoProcessor
import com.visordatossig.alerta.report.ReportRepository
import com.visordatossig.alerta.report.ReportSender
import com.visordatossig.alerta.report.WorkManagerReportScheduler
import com.visordatossig.alerta.route.RouteRepository
import com.visordatossig.alerta.validador.ValidadorRepository
import com.visordatossig.alerta.map.IncidentLocator
import com.visordatossig.alerta.network.LugaresApi
import com.visordatossig.alerta.network.PushApi
import com.visordatossig.alerta.places.PlacesRepository
import com.visordatossig.alerta.push.NotificationRouter
import com.visordatossig.alerta.push.PushDeviceStore
import com.visordatossig.alerta.push.PushPlatform
import com.visordatossig.alerta.push.PushRegistrar
import com.visordatossig.alerta.push.WorkManagerPushScheduler
import androidx.room.Room
import com.visordatossig.alerta.network.CuentasApi
import com.visordatossig.alerta.offline.AlertaCoreGraphValidator
import com.visordatossig.alerta.offline.AlertaCoreOfflineRouter
import com.visordatossig.alerta.offline.CopyOfflineRouteFallback
import com.visordatossig.alerta.offline.OfflineCopyApi
import com.visordatossig.alerta.offline.OfflineCopyCoordinator
import com.visordatossig.alerta.offline.OfflineCopyScheduler
import com.visordatossig.alerta.offline.OfflineCopyStore
import com.visordatossig.alerta.offline.OfflineCopySync
import com.visordatossig.alerta.offline.OfflineRouteFallback
import com.visordatossig.alerta.offline.OfflineRouter
import com.visordatossig.alerta.offline.WorkManagerOfflineCopyScheduler
import com.visordatossig.alerta.network.TokenRefresher
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.EncryptedSessionStore
import com.visordatossig.alerta.session.SessionStore
import com.visordatossig.alerta.session.SharedPreferencesStorage
import com.visordatossig.alerta.session.TinkSessionCipher
import com.visordatossig.alerta.settings.TemaRepository
import com.visordatossig.alerta.turno.AndroidTurnoServicio
import com.visordatossig.alerta.turno.ApiPosicionSender
import com.visordatossig.alerta.turno.TurnoController
import com.visordatossig.alerta.turno.TurnoStore
import com.visordatossig.alerta.turno.WorkManagerFinScheduler
import dagger.Module
import dagger.Provides
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import kotlinx.serialization.json.Json
import okhttp3.OkHttpClient
import okhttp3.logging.HttpLoggingInterceptor
import retrofit2.Retrofit
import java.io.File
import java.time.Clock
import java.util.concurrent.TimeUnit
import javax.inject.Named
import javax.inject.Singleton

@Module
@InstallIn(SingletonComponent::class)
object AppModule {

    private const val PLAIN = "plain"
    private const val AUTHED = "authed"
    /** Solo el id del dispositivo en el servidor (no es secreto; el token de FCM nunca se guarda). */
    private const val PUSH_PREFS = "alerta_push"

    @Provides
    @Singleton
    fun provideConfig(@ApplicationContext context: Context): AppConfig = AppConfig.fromContext(context)

    @Provides
    @Singleton
    fun provideJson(): Json = ApiJson

    @Provides
    @Singleton
    fun provideClock(): Clock = Clock.systemUTC()

    @Provides
    @Singleton
    fun provideSessionStore(@ApplicationContext context: Context, json: Json): SessionStore =
        EncryptedSessionStore(SharedPreferencesStorage(context), TinkSessionCipher(context), json)

    @Provides
    @Singleton
    @Named(PLAIN)
    fun providePlainClient(): OkHttpClient {
        val builder = OkHttpClient.Builder()
            .connectTimeout(20, TimeUnit.SECONDS)
            .readTimeout(30, TimeUnit.SECONDS)
            .writeTimeout(30, TimeUnit.SECONDS)
        // BASIC registra método, URL y código; nunca encabezados ni cuerpos (tokens). Solo en debug.
        if (BuildConfig.DEBUG) builder.addInterceptor(HttpLoggingInterceptor().apply { level = HttpLoggingInterceptor.Level.BASIC })
        return builder.build()
    }

    @Provides
    @Singleton
    fun provideAuthApi(@Named(PLAIN) client: OkHttpClient, config: AppConfig, json: Json): AlertaAuthApi =
        retrofit(client, config, json).create(AlertaAuthApi::class.java)

    @Provides
    @Singleton
    fun provideTokenRefresher(authApi: AlertaAuthApi, store: SessionStore): TokenRefresher = TokenRefresher(authApi, store)

    @Provides
    @Singleton
    @Named(AUTHED)
    fun provideAuthedClient(@Named(PLAIN) plain: OkHttpClient, store: SessionStore, refresher: TokenRefresher, clock: Clock): OkHttpClient =
        plain.newBuilder().addInterceptor(AuthInterceptor(store, refresher, clock)).build()

    @Provides
    @Singleton
    fun provideCuentasApi(@Named(AUTHED) client: OkHttpClient, config: AppConfig, json: Json): CuentasApi =
        retrofit(client, config, json).create(CuentasApi::class.java)

    @Provides
    @Singleton
    fun provideAuthRepository(
        authApi: AlertaAuthApi,
        cuentasApi: CuentasApi,
        store: SessionStore,
        json: Json,
        push: PushRegistrar,
        turno: TurnoController,
    ): AuthRepository = AuthRepository(authApi, cuentasApi, store, json, push, turno)

    @Provides
    @Singleton
    fun provideLugaresApi(@Named(AUTHED) client: OkHttpClient, config: AppConfig, json: Json): LugaresApi =
        retrofit(client, config, json).create(LugaresApi::class.java)

    @Provides
    @Singleton
    fun providePushApi(@Named(AUTHED) client: OkHttpClient, config: AppConfig, json: Json): PushApi =
        retrofit(client, config, json).create(PushApi::class.java)

    @Provides
    @Singleton
    fun providePlacesRepository(api: LugaresApi): PlacesRepository = PlacesRepository(api)

    @Provides
    @Singleton
    fun provideIncidentLocator(places: PlacesRepository, incidents: PublicIncidentsRepository): IncidentLocator = IncidentLocator(places, incidents)

    /** Avisos push: FCM solo en compilaciones con app/google-services.json (src/pushFcm); si no, sin push (src/pushNone). */
    @Provides
    @Singleton
    fun providePushRegistrar(@ApplicationContext context: Context, api: PushApi, store: SessionStore, json: Json): PushRegistrar =
        PushRegistrar(
            api = api,
            tokens = PushPlatform.tokenSource(context),
            store = PushDeviceStore(SharedPreferencesStorage(context, PUSH_PREFS), json),
            session = store,
            scheduler = WorkManagerPushScheduler(context),
        )

    /** Modo claro u oscuro elegido con el botón de tema (S22). */
    @Provides
    @Singleton
    fun provideTemaRepository(@ApplicationContext context: Context): TemaRepository =
        TemaRepository(SharedPreferencesStorage(context, TemaRepository.PREFS))

    @Provides
    @Singleton
    fun provideNotificationRouter(): NotificationRouter = NotificationRouter()

    @Provides
    @Singleton
    fun provideIncidentesApi(@Named(AUTHED) client: OkHttpClient, config: AppConfig, json: Json): IncidentesApi =
        retrofit(client, config, json).create(IncidentesApi::class.java)

    /** Estilo del mapa base (S35): el oscuro del servidor, ajustado en el teléfono, con copia en la caché de la app. */
    @Provides
    @Singleton
    fun provideEstiloMapaRepository(@ApplicationContext context: Context, @Named(PLAIN) client: OkHttpClient): EstiloMapaRepository =
        EstiloMapaRepository(OkHttpEstiloRed(client), ArchivoEstiloDisco(java.io.File(context.cacheDir, "mapa/estilo-oscuro.json")))

    /** Photon y OSRM de maps.devhooh.com: cliente sin sesión (el token nunca sale hacia el servidor de mapas). */
    @Provides
    @Singleton
    fun provideMapServerApi(@Named(PLAIN) client: OkHttpClient, config: AppConfig, json: Json): MapServerApi =
        apiRetrofit(config.mapServerUrl, client, json).create(MapServerApi::class.java)

    @Provides
    @Singleton
    fun provideDatabase(@ApplicationContext context: Context): AlertaDatabase =
        Room.databaseBuilder(context, AlertaDatabase::class.java, AlertaDatabase.NAME)
            .addMigrations(AlertaDatabase.MIGRATION_1_2)
            .build()

    @Provides
    fun providePendingReportDao(database: AlertaDatabase): PendingReportDao = database.pendingReports()

    @Provides
    fun providePendingExecutionDao(database: AlertaDatabase): PendingExecutionDao = database.pendingExecutions()

    @Provides
    @Singleton
    fun provideCuadrillasApi(@Named(AUTHED) client: OkHttpClient, config: AppConfig, json: Json): CuadrillasApi =
        retrofit(client, config, json).create(CuadrillasApi::class.java)

    @Provides
    @Singleton
    fun provideExecutionSender(dao: PendingExecutionDao, api: CuadrillasApi, clock: Clock): ExecutionSender =
        ExecutionSender(dao, api, clock)

    @Provides
    @Singleton
    fun provideCuadrillaRepository(
        @ApplicationContext context: Context,
        dao: PendingExecutionDao,
        sender: ExecutionSender,
        api: CuadrillasApi,
    ): CuadrillaRepository = CuadrillaRepository(dao, sender, api, WorkManagerExecutionScheduler(context))

    /**
     * Turno de cuadrilla con GPS (S29, D1, C7): estado en `alerta_turno`, posiciones con `POST /api/cuadrillas/posicion`,
     * ejecuciones en cola de Room y hora con la zona del teléfono (`fechaDispositivo` con su desfase).
     */
    @Provides
    @Singleton
    fun provideTurnoController(
        @ApplicationContext context: Context,
        store: SessionStore,
        api: CuadrillasApi,
        dao: PendingExecutionDao,
    ): TurnoController = TurnoController(
        store = TurnoStore(SharedPreferencesStorage(context, TurnoStore.PREFS)),
        session = store,
        sender = ApiPosicionSender(api),
        enCola = { dao.pending().size },
        servicio = AndroidTurnoServicio(context),
        fin = WorkManagerFinScheduler(context),
        clock = Clock.systemDefaultZone(),
    )

    @Provides
    @Singleton
    fun provideReportSender(dao: PendingReportDao, api: IncidentesApi, clock: Clock): ReportSender = ReportSender(dao, api, clock)

    @Provides
    @Singleton
    fun provideReportRepository(@ApplicationContext context: Context, dao: PendingReportDao, sender: ReportSender, api: IncidentesApi, clock: Clock): ReportRepository =
        ReportRepository(dao, sender, api, WorkManagerReportScheduler(context), clock)

    @Provides
    @Singleton
    fun provideCatalogRepository(api: IncidentesApi): CatalogRepository = CatalogRepository(api)

    @Provides
    @Singleton
    fun provideRouteRepository(mapServer: MapServerApi, api: IncidentesApi): RouteRepository = RouteRepository(mapServer, api)

    @Provides
    @Singleton
    fun providePublicIncidentsRepository(api: IncidentesApi): PublicIncidentsRepository = PublicIncidentsRepository(api)

    @Provides
    @Singleton
    fun provideValidadorRepository(api: IncidentesApi): ValidadorRepository = ValidadorRepository(api)

    @Provides
    @Singleton
    fun provideLocationProvider(@ApplicationContext context: Context): LocationProvider = FusedLocationProvider(context)

    @Provides
    @Singleton
    fun providePhotoProcessor(): PhotoProcessor = PhotoProcessor()

    @Provides
    @Singleton
    fun provideGoogleIdTokenProvider(config: AppConfig): GoogleIdTokenProvider = CredentialManagerGoogleIdTokenProvider(config)

    // --- Ruteo sin conexión del equipo (D43, PT-62): copia en filesDir, descarga con WorkManager, cálculo con alerta-core ---

    @Provides
    @Singleton
    fun provideOfflineCopyApi(@Named(AUTHED) client: OkHttpClient, config: AppConfig, json: Json): OfflineCopyApi =
        retrofit(client, config, json).create(OfflineCopyApi::class.java)

    @Provides
    @Singleton
    fun provideOfflineCopyStore(@ApplicationContext context: Context, json: Json): OfflineCopyStore =
        OfflineCopyStore(File(context.filesDir, OfflineCopyStore.DIRECTORY), json)

    @Provides
    @Singleton
    fun provideOfflineCopySync(api: OfflineCopyApi, store: OfflineCopyStore, clock: Clock): OfflineCopySync =
        OfflineCopySync(api, store, AlertaCoreGraphValidator, clock)

    @Provides
    @Singleton
    fun provideOfflineCopyScheduler(@ApplicationContext context: Context): OfflineCopyScheduler = WorkManagerOfflineCopyScheduler(context)

    @Provides
    @Singleton
    fun provideOfflineCopyCoordinator(store: SessionStore, scheduler: OfflineCopyScheduler, sync: OfflineCopySync): OfflineCopyCoordinator =
        OfflineCopyCoordinator(store, scheduler, sync)

    @Provides
    @Singleton
    fun provideOfflineRouter(store: OfflineCopyStore, clock: Clock): OfflineRouter = AlertaCoreOfflineRouter(store, clock)

    @Provides
    @Singleton
    fun provideOfflineRouteFallback(router: OfflineRouter): OfflineRouteFallback = CopyOfflineRouteFallback(router)

    private fun retrofit(client: OkHttpClient, config: AppConfig, json: Json): Retrofit =
        apiRetrofit(config.apiBaseUrl, client, json)
}
