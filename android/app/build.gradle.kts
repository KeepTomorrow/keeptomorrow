import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

// The release key lives outside the repo. Build with -Pkeeptomorrow.signing=<path to keystore.properties>.
val signing = providers.gradleProperty("keeptomorrow.signing").orNull?.let { path ->
    Properties().apply { file(path).inputStream().use { load(it) } }
}

android {
    namespace = "app.keeptomorrow"
    compileSdk = 37
    compileSdkMinor = 1

    defaultConfig {
        applicationId = "app.keeptomorrow"
        minSdk = 29
        targetSdk = 36
        versionCode = 3 // Locked phones update themselves only to a higher one (AppUpdates).
        versionName = "1.0.0-beta.2"
        buildConfigField("String", "SERVER_URL", "\"https://keeptomorrow.app\"")
    }

    signingConfigs {
        if (signing != null) create("release") {
            storeFile = file(signing.getProperty("storeFile"))
            storePassword = signing.getProperty("storePassword")
            keyAlias = signing.getProperty("keyAlias")
            keyPassword = signing.getProperty("keyPassword")
            enableV3Signing = true // Lets the key be rotated later.
        }
    }

    buildTypes {
        debug {
            buildConfigField("String", "SERVER_URL", "\"http://10.0.2.2:8787\"") // A local dev server, seen from the emulator.
        }
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("release")
        }
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    packaging {
        // Bouncy Castle (used by Kadb) ships the same licence files in several jars.
        resources.pickFirsts += setOf("META-INF/LICENSE.md", "META-INF/NOTICE.md", "META-INF/versions/9/OSGI-INF/MANIFEST.MF")
    }
}

dependencies {
    implementation(platform("androidx.compose:compose-bom:2026.06.01"))
    implementation("androidx.compose.material3:material3")
    implementation("androidx.activity:activity-compose:1.13.0")
    implementation("com.flyfishxu:kadb:2.1.5") // Talks to the phone's own adb, for setup without a PC.
    implementation("com.squareup.okio:okio:3.18.2")
    implementation("org.bouncycastle:bcprov-jdk18on:1.86") // Checks the signature on list updates.
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.11.0")
    testImplementation("junit:junit:4.13.2")
}

// An app without its gambling list would block nothing, so refuse to build one.
val checkLists = tasks.register("checkLists") {
    val list = layout.projectDirectory.file("src/main/assets/blocklist/hagezi-gambling.txt").asFile
    doLast {
        check(list.length() > 1_000_000) { "Gambling list missing or too small. Run scripts/update-lists.sh first." }
    }
}
tasks.named("preBuild") { dependsOn(checkLists) }
