// Nkuplay 的安卓界面（Kotlin + Jetpack Compose）。引擎是 Rust，构建时由 app 模块调 cargo-ndk 编好放进来。
//
// 依赖从哪里下：默认官方源（Google Maven、Maven Central）。连不上 Google 的机器在 Gradle 用户目录的
// gradle.properties 里写一行 `nkuplay.mirror=aliyun`，改走阿里云的镜像。

pluginManagement {
    val aliyun = providers.gradleProperty("nkuplay.mirror").orNull == "aliyun"
    repositories {
        if (aliyun) {
            maven("https://maven.aliyun.com/repository/gradle-plugin")
            maven("https://maven.aliyun.com/repository/google")
            maven("https://maven.aliyun.com/repository/public")
        } else {
            gradlePluginPortal()
            google()
            mavenCentral()
        }
    }
}

dependencyResolutionManagement {
    val aliyun = providers.gradleProperty("nkuplay.mirror").orNull == "aliyun"
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        if (aliyun) {
            maven("https://maven.aliyun.com/repository/google")
            maven("https://maven.aliyun.com/repository/public")
        } else {
            google()
            mavenCentral()
        }
    }
}

rootProject.name = "Nkuplay"
include(":app")
