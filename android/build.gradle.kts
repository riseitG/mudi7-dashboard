plugins {
    id("com.android.application") version "9.5.3"
}

// The signing key lives outside the repository. Without it, the APK gets a throwaway debug key.
val keystore: String? = System.getenv("ANDROID_KEYSTORE")

android {
    namespace = "io.github.riseitg.mudi"
    compileSdk = 36

    defaultConfig {
        applicationId = "io.github.riseitg.mudi"
        minSdk = 26
        targetSdk = 36
        // Android only installs an update if this number does not go down.
        versionCode = System.getenv("GITHUB_RUN_NUMBER")?.toInt() ?: 1
        versionName = "1.0.$versionCode"
    }

    signingConfigs {
        if (keystore != null) create("release") {
            storeFile = file(keystore)
            storeType = "PKCS12"
            storePassword = System.getenv("ANDROID_KEYSTORE_PASSWORD")
            keyAlias = "mudi"
            keyPassword = storePassword
        }
    }

    buildTypes {
        release { signingConfig = signingConfigs.getByName(if (keystore != null) "release" else "debug") }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    testImplementation("junit:junit:4.13.2")
}
