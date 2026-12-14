import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.URI
import java.security.MessageDigest
import java.util.zip.ZipFile

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

// 默认打包这两种：真机（arm64）和模拟器（x86_64）。发版只要真机的：`-Pnkuplay.abis=arm64-v8a`。
val androidAbis = providers.gradleProperty("nkuplay.abis").orNull?.split(",")?.map { it.trim() }
    ?: listOf("arm64-v8a", "x86_64")
val ndkVersionName = "29.0.14206865"
// 仓库根目录：Rust 的工作区在那里。
val repoRoot: File = rootDir.resolve("../..").canonicalFile

// 版本号和 Windows 版一样取 Cargo.toml 的 workspace.package.version，发版只改那一处（和 Nkuplay.csproj）。
// 版本代码按“主 × 10000 + 次 × 100 + 修订”算，新版总比旧版大。
val appVersion: String = Regex("""(?m)^version = "([^"]+)"""")
    .find(repoRoot.resolve("Cargo.toml").readText())?.groupValues?.get(1)
    ?: error("Cargo.toml 里没有 version")
val appVersionCode: Int = appVersion.split(".").map { it.takeWhile(Char::isDigit).toInt() }
    .let { (major, minor, patch) -> major * 10000 + minor * 100 + patch }

// 正式签名：密钥文件、密码、别名从环境变量读（本地是用户级环境变量，发版时 CI 从 secret 注入），
// 不写进任何文件。没设时 release 包退回调试签名，只能自己试，不能发。
val releaseKeystore: String? = providers.environmentVariable("NKUPLAY_KEYSTORE").orNull

android {
    namespace = "io.github.subarudesu7.nkuplay"
    // 现在的 Compose 要求按 37.1 编。
    compileSdk {
        version = release(37) {
            minorApiLevel = 1
        }
    }
    ndkVersion = ndkVersionName

    defaultConfig {
        applicationId = "io.github.subarudesu7.nkuplay"
        // Android 12 起才有背后模糊（玻璃），只支持这些机型。
        minSdk = 31
        targetSdk = 36
        versionCode = appVersionCode
        versionName = appVersion
        // 引擎只编了这两种，别的依赖（JNA 等）带的其他 ABI 不打进来，免得 32 位机装上就崩。
        ndk {
            abiFilters += androidAbis
        }
    }

    signingConfigs {
        create("release") {
            if (releaseKeystore != null) {
                storeFile = file(releaseKeystore)
                storePassword = providers.environmentVariable("NKUPLAY_KEYSTORE_PASSWORD").orNull
                keyAlias = providers.environmentVariable("NKUPLAY_KEY_ALIAS").orNull ?: "nkuplay"
                // PKCS12 的密钥库里，密钥的密码就是库的密码。
                keyPassword = storePassword
            }
        }
    }

    buildTypes {
        release {
            signingConfig = signingConfigs.getByName(if (releaseKeystore != null) "release" else "debug")
        }
    }

    buildFeatures {
        compose = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    packaging {
        jniLibs {
            // media-kit 的包里带的 JNI 小库我们不用。
            excludes += "**/libmediakitandroidhelper.so"
        }
    }
}

/** 编 Rust 引擎（nkuplay-ffi）的安卓动态库：输出目录里每种 ABI 一个文件夹。 */
abstract class CargoNdk : DefaultTask() {
    @get:Input abstract val abis: ListProperty<String>
    @get:Input abstract val platform: Property<Int>
    @get:Input abstract val release: Property<Boolean>
    @get:Internal abstract val workspace: DirectoryProperty
    @get:Internal abstract val ndk: DirectoryProperty
    @get:InputFiles abstract val sources: ConfigurableFileCollection
    @get:OutputDirectory abstract val outputDir: DirectoryProperty
    @get:Inject abstract val exec: ExecOperations

    init {
        // 每次都交给 cargo 判断要不要重编：凭证是编译时从环境变量读的，只改了环境变量 Gradle 看不出来，
        // cargo 看得出来（没变时几秒就过）。
        outputs.upToDateWhen { false }
    }

    @TaskAction
    fun build() {
        val out = outputDir.get().asFile
        out.deleteRecursively()
        exec.exec {
            workingDir = workspace.get().asFile
            environment("ANDROID_NDK_HOME", ndk.get().asFile.path)
            val targets = abis.get().flatMap { listOf("-t", it) }
            val profile = if (release.get()) listOf("--release") else emptyList()
            commandLine(
                listOf("cargo", "ndk") + targets +
                    listOf("-P", platform.get().toString(), "-o", out.path, "build", "-p", "nkuplay-ffi") + profile,
            )
        }
    }
}

/** 按编好的库生成 UniFFI 的 Kotlin 绑定。 */
abstract class UniffiKotlin : DefaultTask() {
    @get:InputDirectory abstract val libraries: DirectoryProperty
    @get:Internal abstract val workspace: DirectoryProperty
    @get:OutputDirectory abstract val outputDir: DirectoryProperty
    @get:Inject abstract val exec: ExecOperations

    @TaskAction
    fun generate() {
        val out = outputDir.get().asFile
        out.deleteRecursively()
        // 哪种 ABI 的库都行，绑定只看库里记的接口。
        val library = libraries.get().asFile.walkTopDown().first { it.name == "libnkuplay_ffi.so" }
        exec.exec {
            workingDir = workspace.get().asFile
            commandLine(
                "cargo", "run", "-q", "-p", "nkuplay-bindgen", "--",
                "generate", "--library", library.path, "--language", "kotlin",
                "--out-dir", out.path, "--no-format",
            )
        }
    }
}

/**
 * 下载 media-kit 编好的 libmpv（GitHub media-kit/libmpv-android-video-build，full 版，LGPL），
 * 核对 sha256，取出每种 ABI 的 libmpv.so。
 */
abstract class FetchLibmpv : DefaultTask() {
    @get:Input abstract val release: Property<String>
    /** ABI 到 jar 的 sha256。 */
    @get:Input abstract val digests: MapProperty<String, String>
    /** 下载用的 HTTP 代理（`主机:端口`）；没设时直连。代理连不上也会再直连试。 */
    @get:Input @get:Optional abstract val proxy: Property<String>
    /** 下载过的 jar 存在这里（Gradle 用户目录），清理构建目录以后不用重下。 */
    @get:Internal abstract val cacheDir: DirectoryProperty
    @get:OutputDirectory abstract val outputDir: DirectoryProperty

    @TaskAction
    fun fetch() {
        val out = outputDir.get().asFile
        out.deleteRecursively()
        val cache = cacheDir.get().asFile.resolve(release.get()).apply { mkdirs() }
        for ((abi, digest) in digests.get()) {
            val name = "full-$abi.jar"
            val jar = File(cache, name)
            if (!jar.isFile || sha256(jar) != digest) {
                download(
                    "https://github.com/media-kit/libmpv-android-video-build/releases/download/${release.get()}/$name",
                    jar,
                )
            }
            val got = sha256(jar)
            check(got == digest) { "$name 的 sha256 不对：$got" }
            ZipFile(jar).use { zip ->
                val entry = zip.getEntry("lib/$abi/libmpv.so") ?: error("$name 里没有 libmpv.so")
                val target = File(out, "$abi/libmpv.so").apply { parentFile.mkdirs() }
                zip.getInputStream(entry).use { input -> target.outputStream().use { input.copyTo(it) } }
            }
        }
    }

    /** 下载到 `target`：先走代理（设了的话）再直连，各试三次；先写临时文件，下完才改名。 */
    private fun download(url: String, target: File) {
        val routes = listOfNotNull(
            proxy.orNull?.split(":")?.let { (host, port) -> Proxy(Proxy.Type.HTTP, InetSocketAddress(host, port.toInt())) },
            Proxy.NO_PROXY,
        )
        val partial = File(target.path + ".part")
        var last: Exception? = null
        for (route in routes) {
            repeat(3) {
                try {
                    logger.lifecycle("下载 $url（${if (route == Proxy.NO_PROXY) "直连" else "代理 $route"}）")
                    val connection = URI(url).toURL().openConnection(route) as HttpURLConnection
                    connection.connectTimeout = 15_000
                    connection.readTimeout = 60_000
                    connection.inputStream.use { input -> partial.outputStream().use { input.copyTo(it) } }
                    target.delete()
                    check(partial.renameTo(target)) { "没能存成 $target" }
                    return
                } catch (error: IOException) {
                    last = error
                    logger.warn("下载没成功：$error")
                }
            }
        }
        throw GradleException("下载失败：$url", last)
    }

    private fun sha256(file: File): String =
        MessageDigest.getInstance("SHA-256").digest(file.readBytes()).joinToString("") { "%02x".format(it) }
}

val ndkDir = androidComponents.sdkComponents.sdkDirectory.map { it.dir("ndk/$ndkVersionName") }

val fetchLibmpv = tasks.register<FetchLibmpv>("fetchLibmpv") {
    release.set("v1.1.11")
    digests.set(
        mapOf(
            "arm64-v8a" to "cdb54c5cf24725623ca717bbbd6d991031d625a377460bd128f19c2dffe189bd",
            "x86_64" to "848936cfd7333077f21759adaca4a9e1a5647891da2e42ab211c5bdc30f4535d",
        ),
    )
    // 连 GitHub 要代理的机器在 Gradle 用户目录的 gradle.properties 里写 `nkuplay.proxy=127.0.0.1:端口`。
    proxy.set(providers.gradleProperty("nkuplay.proxy"))
    cacheDir.set(File(gradle.gradleUserHomeDir, "caches/nkuplay/libmpv"))
    outputDir.set(layout.buildDirectory.dir("libmpv"))
}

androidComponents {
    onVariants { variant ->
        val name = variant.name.replaceFirstChar { it.uppercase() }
        val release = variant.buildType == "release"
        val cargo = tasks.register<CargoNdk>("cargoNdk$name") {
            abis.set(androidAbis)
            platform.set(31)
            this.release.set(release)
            workspace.set(repoRoot)
            ndk.set(ndkDir)
            sources.from(
                fileTree(repoRoot.resolve("crates")) { include("**/*.rs", "**/Cargo.toml", "**/build.rs") },
                repoRoot.resolve("Cargo.toml"),
                repoRoot.resolve("Cargo.lock"),
            )
            outputDir.set(layout.buildDirectory.dir("rust/${variant.name}"))
        }
        val bindings = tasks.register<UniffiKotlin>("uniffiKotlin$name") {
            libraries.set(cargo.flatMap { it.outputDir })
            workspace.set(repoRoot)
            outputDir.set(layout.buildDirectory.dir("generated/uniffi/${variant.name}"))
        }
        variant.sources.jniLibs?.addGeneratedSourceDirectory(cargo, CargoNdk::outputDir)
        variant.sources.jniLibs?.addGeneratedSourceDirectory(fetchLibmpv, FetchLibmpv::outputDir)
        variant.sources.kotlin?.addGeneratedSourceDirectory(bindings, UniffiKotlin::outputDir)
    }
}

dependencies {
    implementation(platform("androidx.compose:compose-bom:2026.12.00"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.activity:activity-compose:1.13.0")
    // 打开网页（Bangumi 授权页等）用 Custom Tabs。
    implementation("androidx.browser:browser:1.10.0")
    implementation("androidx.core:core-ktx:1.19.1")
    // 玻璃的背后模糊（基于 RenderEffect）。
    implementation("dev.chrisbanes.haze:haze:2.2.0")
    implementation("dev.chrisbanes.haze:haze-blur:2.2.0")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.11.1")
    // 海报、剧照：网上的图和缓存里的本地文件。
    implementation("io.coil-kt.coil3:coil-compose:3.7.0")
    implementation("io.coil-kt.coil3:coil-network-okhttp:3.7.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.11.0")
    // UniFFI 生成的 Kotlin 绑定用 JNA 调 Rust 库。
    implementation("net.java.dev.jna:jna:5.19.1@aar")
}
