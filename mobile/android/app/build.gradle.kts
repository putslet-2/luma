import java.util.Properties

plugins {
    id("com.android.application")
    // The Flutter Gradle Plugin must be applied after the Android and Kotlin Gradle plugins.
    id("dev.flutter.flutter-gradle-plugin")
}

// Release signing comes from android/key.properties (never committed; see README "Android release"), or from the
// file named by LUMA_KEY_PROPERTIES. Release builds refuse to run without it instead of falling back to the debug key.
val keyPropertiesFile = System.getenv("LUMA_KEY_PROPERTIES")?.let { file(it) } ?: rootProject.file("key.properties")
val keyProperties = Properties().apply { if (keyPropertiesFile.exists()) keyPropertiesFile.inputStream().use { load(it) } }
val hasReleaseKey = keyPropertiesFile.exists()

android {
    namespace = "app.luma.luma"
    compileSdk = flutter.compileSdkVersion
    ndkVersion = flutter.ndkVersion

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    defaultConfig {
        applicationId = "app.luma.luma"
        minSdk = flutter.minSdkVersion
        targetSdk = flutter.targetSdkVersion
        // From pubspec.yaml (version: name+code).
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    signingConfigs {
        create("release") {
            if (hasReleaseKey) {
                storeFile = keyPropertiesFile.parentFile.resolve(keyProperties.getProperty("storeFile"))
                storePassword = keyProperties.getProperty("storePassword")
                keyAlias = keyProperties.getProperty("keyAlias")
                keyPassword = keyProperties.getProperty("keyPassword")
            }
        }
    }

    buildTypes {
        release {
            signingConfig = signingConfigs.getByName("release")
            isMinifyEnabled = true
            isShrinkResources = true
        }
    }
}

gradle.taskGraph.whenReady {
    if (!hasReleaseKey && allTasks.any { it.name.endsWith("Release") && it.project == project }) {
        throw GradleException("Release builds need a signing key: create android/key.properties (see README, \"Android release\").")
    }
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
    }
}

flutter {
    source = "../.."
}
