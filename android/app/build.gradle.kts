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
    ndkVersion = "28.2.13676358"

    defaultConfig {
        applicationId = "app.keeptomorrow"
        minSdk = 29
        targetSdk = 36
        versionCode = 13 // Locked phones update themselves only to a higher one (AppUpdates).
        versionName = "1.0.0-beta.12"
        buildConfigField("String", "SERVER_URL", "\"https://keeptomorrow.app\"")
    }

    flavorDimensions += "edition"
    productFlavors {
        create("full") {
            dimension = "edition"
            buildConfigField("Boolean", "SUPPORTS_STRICT", "true")
            buildConfigField("Boolean", "HAS_GUARD", "false") // No Accessibility outside Google Play.
        }
        create("play") {
            dimension = "edition"
            applicationIdSuffix = ".play"
            buildConfigField("Boolean", "SUPPORTS_STRICT", "false")
            buildConfigField("Boolean", "HAS_GUARD", "true")
        }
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

    bundle {
        language {
            // Keep all 16 languages in the Play base APK so the in-app language picker works offline.
            enableSplit = false
        }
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
    "fullImplementation"("com.flyfishxu:kadb:2.1.5") // Talks to the phone's own adb, for setup without a PC.
    "fullImplementation"("com.squareup.okio:okio:3.18.2")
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
abstract class BuildTcpDns : Exec() {
    @get:OutputDirectory abstract val jniLibs: DirectoryProperty
}

val nativeSource = rootProject.file("tcp-dns")
val ndkDirectory = androidComponents.sdkComponents.ndkDirectory
val cargoHome = providers.environmentVariable("CARGO_HOME").orNull?.let { nativeSource.resolve(it) }
    ?: File(System.getProperty("user.home"), ".cargo")
val inheritedRustFlags = providers.environmentVariable("CARGO_ENCODED_RUSTFLAGS").orNull
    ?: providers.environmentVariable("RUSTFLAGS").orNull.orEmpty().trim().split(Regex("\\s+")).joinToString("\u001f")
// Rust includes source locations in panic messages even in stripped release libraries.
val rustFlags = listOf(
    inheritedRustFlags,
    "--remap-path-prefix=${cargoHome.canonicalPath}=cargo",
    "--remap-path-prefix=${rootProject.projectDir.parentFile.canonicalPath}=source",
).filter { it.isNotEmpty() }.joinToString("\u001f")
androidComponents.onVariants { variant ->
    val buildTcpDns = tasks.register<BuildTcpDns>("build${variant.name.replaceFirstChar { it.uppercase() }}TcpDns") {
        workingDir(nativeSource)
        inputs.files(fileTree(nativeSource) { include("Cargo.toml", "Cargo.lock", "src/**/*.rs") })
        inputs.property("ndkVersion", android.ndkVersion!!)
        inputs.property("rustFlags", rustFlags)
        environment("CARGO_ENCODED_RUSTFLAGS", rustFlags)
        doFirst {
            environment("ANDROID_NDK_HOME", ndkDirectory.get().asFile)
            commandLine("cargo", "ndk", "--platform", "29", "-t", "arm64-v8a", "-t", "armeabi-v7a",
                "-t", "x86", "-t", "x86_64", "-o", jniLibs.get().asFile, "build", "--release", "--locked")
        }
    }
    variant.sources.jniLibs?.addGeneratedSourceDirectory(buildTcpDns, BuildTcpDns::jniLibs)
}
tasks.named("preBuild") { dependsOn(checkLists) }
