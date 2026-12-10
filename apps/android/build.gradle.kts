plugins {
    id("com.android.application") version "9.5.3" apply false
    // Compose 的编译器插件；版本也决定了 AGP 自带的 Kotlin 用哪一版。
    id("org.jetbrains.kotlin.plugin.compose") version "2.5.0" apply false
}
