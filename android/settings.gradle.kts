pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositories {
        google()
        mavenCentral()
        // Only for Kadb's pairing crypto (spake2-java), which is built from its GitHub source.
        maven("https://jitpack.io") { content { includeGroup("com.github.Flyfish233") } }
    }
}

rootProject.name = "keeptomorrow"
include(":app")
