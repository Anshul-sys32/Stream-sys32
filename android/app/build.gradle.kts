plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}
val appVersion = rootProject.file("../VERSION").readText().trim()
require(Regex("(0|[1-9][0-9]{0,2})\\.(0|[1-9][0-9]{0,2})\\.(0|[1-9][0-9]{0,2})").matches(appVersion))
val versionParts = appVersion.split(".").map { it.toInt() }

android {
    buildFeatures { buildConfig = true }
    namespace = "io.sys32.stream"
    compileSdk = 35
    defaultConfig {
        applicationId = "io.sys32.stream"
        minSdk = 26
        targetSdk = 35
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        versionCode = versionParts[0] * 1_000_000 + versionParts[1] * 1000 + versionParts[2] + 1
        versionName = appVersion
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    packaging {
        resources.excludes += setOf("META-INF/versions/9/OSGI-INF/MANIFEST.MF", "META-INF/INDEX.LIST", "META-INF/DEPENDENCIES")
        resources.merges += setOf("META-INF/LICENSE.md", "META-INF/NOTICE.md", "META-INF/LICENSE", "META-INF/NOTICE")
    }
}

dependencies {
    implementation("com.google.zxing:core:3.4.1")
    implementation("com.microsoft.onnxruntime:onnxruntime-android:1.23.2")
    implementation("org.bouncycastle:bcpkix-jdk18on:1.87")
    testImplementation("junit:junit:4.13.2")
    androidTestImplementation("androidx.test:runner:1.6.2")
    androidTestImplementation("junit:junit:4.13.2")
}
