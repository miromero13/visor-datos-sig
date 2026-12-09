package com.visordatossig.alerta.di

import android.content.Context
import com.visordatossig.alerta.BuildConfig
import com.visordatossig.alerta.auth.AuthRepository
import com.visordatossig.alerta.auth.CredentialManagerGoogleIdTokenProvider
import com.visordatossig.alerta.auth.GoogleIdTokenProvider
import com.visordatossig.alerta.config.AppConfig
import com.visordatossig.alerta.network.AlertaAuthApi
import com.visordatossig.alerta.network.ApiJson
import com.visordatossig.alerta.network.AuthInterceptor
import com.visordatossig.alerta.network.CuentasApi
import com.visordatossig.alerta.network.TokenRefresher
import com.visordatossig.alerta.network.apiRetrofit
import com.visordatossig.alerta.session.EncryptedSessionStore
import com.visordatossig.alerta.session.SessionStore
import com.visordatossig.alerta.session.SharedPreferencesStorage
import com.visordatossig.alerta.session.TinkSessionCipher
import dagger.Module
import dagger.Provides
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import kotlinx.serialization.json.Json
import okhttp3.OkHttpClient
import okhttp3.logging.HttpLoggingInterceptor
import retrofit2.Retrofit
import java.time.Clock
import java.util.concurrent.TimeUnit
import javax.inject.Named
import javax.inject.Singleton

@Module
@InstallIn(SingletonComponent::class)
object AppModule {

    private const val PLAIN = "plain"
    private const val AUTHED = "authed"

    @Provides
    @Singleton
    fun provideConfig(): AppConfig = AppConfig.fromBuildConfig()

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
    fun provideAuthRepository(authApi: AlertaAuthApi, cuentasApi: CuentasApi, store: SessionStore, json: Json): AuthRepository =
        AuthRepository(authApi, cuentasApi, store, json)

    @Provides
    @Singleton
    fun provideGoogleIdTokenProvider(config: AppConfig): GoogleIdTokenProvider = CredentialManagerGoogleIdTokenProvider(config)

    private fun retrofit(client: OkHttpClient, config: AppConfig, json: Json): Retrofit =
        apiRetrofit(config.apiBaseUrl, client, json)
}
