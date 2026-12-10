//! Android 的画面部分：mpv 用 OpenGL ES 渲染，经 EGL 画进界面交来的 Surface（`ANativeWindow`）。
//!
//! EGL 上下文在内核线程上建、一直留在这个线程上。没挂 Surface 时用一个 1×1 的离屏表面让上下文
//! 保持可用（mpv 建、释放渲染上下文时都要求上下文是当前的）。

use crate::sys::{self, RenderFns};
use libloading::Library;
use std::ffi::{c_char, c_int, c_void};
use std::sync::OnceLock;

type EglDisplay = *mut c_void;
type EglConfig = *mut c_void;
type EglContext = *mut c_void;
type EglSurface = *mut c_void;

const EGL_NONE: i32 = 0x3038;
const EGL_RED_SIZE: i32 = 0x3024;
const EGL_GREEN_SIZE: i32 = 0x3023;
const EGL_BLUE_SIZE: i32 = 0x3022;
const EGL_ALPHA_SIZE: i32 = 0x3021;
const EGL_SURFACE_TYPE: i32 = 0x3033;
const EGL_WINDOW_BIT: i32 = 0x0004;
const EGL_PBUFFER_BIT: i32 = 0x0001;
const EGL_RENDERABLE_TYPE: i32 = 0x3040;
const EGL_OPENGL_ES3_BIT: i32 = 0x0040;
const EGL_CONTEXT_CLIENT_VERSION: i32 = 0x3098;
const EGL_WIDTH: i32 = 0x3057;
const EGL_HEIGHT: i32 = 0x3056;
const EGL_OPENGL_ES_API: u32 = 0x30A0;

#[link(name = "EGL")]
unsafe extern "C" {
    fn eglGetDisplay(display_id: *mut c_void) -> EglDisplay;
    fn eglInitialize(display: EglDisplay, major: *mut i32, minor: *mut i32) -> u32;
    fn eglTerminate(display: EglDisplay) -> u32;
    fn eglBindAPI(api: u32) -> u32;
    fn eglChooseConfig(
        display: EglDisplay,
        attributes: *const i32,
        configs: *mut EglConfig,
        size: i32,
        count: *mut i32,
    ) -> u32;
    fn eglCreateContext(
        display: EglDisplay,
        config: EglConfig,
        share: EglContext,
        attributes: *const i32,
    ) -> EglContext;
    fn eglDestroyContext(display: EglDisplay, context: EglContext) -> u32;
    fn eglCreatePbufferSurface(
        display: EglDisplay,
        config: EglConfig,
        attributes: *const i32,
    ) -> EglSurface;
    fn eglCreateWindowSurface(
        display: EglDisplay,
        config: EglConfig,
        window: *mut c_void,
        attributes: *const i32,
    ) -> EglSurface;
    fn eglDestroySurface(display: EglDisplay, surface: EglSurface) -> u32;
    fn eglMakeCurrent(
        display: EglDisplay,
        draw: EglSurface,
        read: EglSurface,
        context: EglContext,
    ) -> u32;
    fn eglSwapBuffers(display: EglDisplay, surface: EglSurface) -> u32;
    fn eglSwapInterval(display: EglDisplay, interval: i32) -> u32;
    fn eglQuerySurface(
        display: EglDisplay,
        surface: EglSurface,
        attribute: i32,
        value: *mut i32,
    ) -> u32;
    fn eglGetProcAddress(name: *const c_char) -> *mut c_void;
    fn eglGetError() -> i32;
}

#[link(name = "android")]
unsafe extern "C" {
    fn ANativeWindow_release(window: *mut c_void);
}

/// 出错时的说明：哪一步、EGL 的错误码。
fn failed(what: &str) -> String {
    // SAFETY: 只读这个线程上一次 EGL 调用的错误码。
    format!("{what} failed (EGL error 0x{:04X})", unsafe {
        eglGetError()
    })
}

/// 交给 mpv 找 OpenGL ES 函数：先问 EGL，找不到（老系统不给核心函数）再到 libGLESv2 里找。
unsafe extern "C" fn get_proc_address(_ctx: *mut c_void, name: *const c_char) -> *mut c_void {
    // SAFETY: `name` 是 mpv 给的以 NUL 结尾的函数名。
    let found = unsafe { eglGetProcAddress(name) };
    if !found.is_null() {
        return found;
    }
    static GLES: OnceLock<Option<Library>> = OnceLock::new();
    let Some(gles) = GLES.get_or_init(|| unsafe { Library::new("libGLESv2.so") }.ok()) else {
        return std::ptr::null_mut();
    };
    // SAFETY: 同上；按名字取地址，不调用。
    let name = unsafe { std::ffi::CStr::from_ptr(name) }.to_bytes_with_nul();
    unsafe { gles.get::<*mut c_void>(name) }
        .map(|symbol| *symbol)
        .unwrap_or(std::ptr::null_mut())
}

/// 正在画进的 Surface。
struct Window {
    /// `ANativeWindow*`，界面交来时加过一次引用，放开时释放。
    native: *mut c_void,
    surface: EglSurface,
}

/// mpv 的 OpenGL ES 渲染上下文、EGL 上下文，以及正在画进的 Surface。只在内核线程上用。
pub struct Renderer {
    fns: RenderFns,
    render: *mut sys::RenderContext,
    display: EglDisplay,
    config: EglConfig,
    context: EglContext,
    /// 没挂 Surface 时让上下文保持当前的 1×1 离屏表面。
    idle: EglSurface,
    shown: Option<Window>,
}

impl Renderer {
    /// 建 EGL 上下文，给已初始化的 mpv 实例 `handle` 建 OpenGL 渲染上下文。
    pub fn new(fns: RenderFns, handle: *mut sys::Handle) -> Result<Self, String> {
        // SAFETY: 都是普通的 EGL 调用；每一步失败都先把前面建的释放掉。
        unsafe {
            let display = eglGetDisplay(std::ptr::null_mut());
            if display.is_null()
                || eglInitialize(display, std::ptr::null_mut(), std::ptr::null_mut()) == 0
            {
                return Err(failed("eglInitialize"));
            }
            eglBindAPI(EGL_OPENGL_ES_API);
            let attributes = [
                EGL_RED_SIZE,
                8,
                EGL_GREEN_SIZE,
                8,
                EGL_BLUE_SIZE,
                8,
                EGL_ALPHA_SIZE,
                0,
                EGL_SURFACE_TYPE,
                EGL_WINDOW_BIT | EGL_PBUFFER_BIT,
                EGL_RENDERABLE_TYPE,
                EGL_OPENGL_ES3_BIT,
                EGL_NONE,
            ];
            let mut config = std::ptr::null_mut();
            let mut count = 0;
            if eglChooseConfig(display, attributes.as_ptr(), &mut config, 1, &mut count) == 0
                || count < 1
            {
                let reason = failed("eglChooseConfig");
                eglTerminate(display);
                return Err(reason);
            }
            let context_attributes = [EGL_CONTEXT_CLIENT_VERSION, 3, EGL_NONE];
            let context = eglCreateContext(
                display,
                config,
                std::ptr::null_mut(),
                context_attributes.as_ptr(),
            );
            if context.is_null() {
                let reason = failed("eglCreateContext");
                eglTerminate(display);
                return Err(reason);
            }
            let size = [EGL_WIDTH, 1, EGL_HEIGHT, 1, EGL_NONE];
            let idle = eglCreatePbufferSurface(display, config, size.as_ptr());
            if idle.is_null() || eglMakeCurrent(display, idle, idle, context) == 0 {
                let reason = failed("eglMakeCurrent");
                if !idle.is_null() {
                    eglDestroySurface(display, idle);
                }
                eglDestroyContext(display, context);
                eglTerminate(display);
                return Err(reason);
            }

            let mut init = sys::OpenglInitParams {
                get_proc_address,
                get_proc_address_ctx: std::ptr::null_mut(),
            };
            let mut params = [
                sys::RenderParam {
                    kind: sys::RENDER_PARAM_API_TYPE,
                    data: sys::RENDER_API_TYPE_OPENGL.as_ptr() as *mut c_void,
                },
                sys::RenderParam {
                    kind: sys::RENDER_PARAM_OPENGL_INIT_PARAMS,
                    data: (&raw mut init).cast(),
                },
                sys::RenderParam {
                    kind: sys::RENDER_PARAM_INVALID,
                    data: std::ptr::null_mut(),
                },
            ];
            let mut render = std::ptr::null_mut();
            let code = (fns.create)(&mut render, handle, params.as_mut_ptr());
            if code < 0 {
                eglMakeCurrent(
                    display,
                    std::ptr::null_mut(),
                    std::ptr::null_mut(),
                    std::ptr::null_mut(),
                );
                eglDestroySurface(display, idle);
                eglDestroyContext(display, context);
                eglTerminate(display);
                return Err(format!(
                    "this libmpv has no OpenGL renderer: {}",
                    fns.error_text(code)
                ));
            }
            Ok(Self {
                fns,
                render,
                display,
                config,
                context,
                idle,
                shown: None,
            })
        }
    }

    /// 以后画进 `target`（`ANativeWindow*`，这里接过那次引用）；先放开上一个。
    pub fn attach(
        &mut self,
        target: crate::Surface,
        _width: u32,
        _height: u32,
        _scale: f64,
    ) -> Result<Option<usize>, String> {
        self.detach();
        let crate::Surface::AndroidWindow(native) = target else {
            return Err("only an Android Surface can be shown here".into());
        };
        let native = native as *mut c_void;
        // SAFETY: `native` 是界面交来的、加过引用的 ANativeWindow；失败时把引用还掉。
        unsafe {
            let surface =
                eglCreateWindowSurface(self.display, self.config, native, [EGL_NONE].as_ptr());
            if surface.is_null() {
                let reason = failed("eglCreateWindowSurface");
                ANativeWindow_release(native);
                return Err(reason);
            }
            if eglMakeCurrent(self.display, surface, surface, self.context) == 0 {
                let reason = failed("eglMakeCurrent");
                eglDestroySurface(self.display, surface);
                ANativeWindow_release(native);
                return Err(reason);
            }
            // 节奏由界面的帧时钟（Choreographer）安排，交换时不再等垂直同步。
            eglSwapInterval(self.display, 0);
            self.shown = Some(Window { native, surface });
        }
        Ok(None)
    }

    /// Surface 的尺寸跟着窗口走，EGL 自己知道；这里只说要不要重画。
    pub fn resize(&mut self, _width: u32, _height: u32, _scale: f64) -> Result<bool, String> {
        Ok(self.shown.is_some())
    }

    /// 放开 Surface：上下文换回离屏表面，销毁窗口表面，还掉 ANativeWindow 的引用。
    pub fn detach(&mut self) {
        let Some(window) = self.shown.take() else {
            return;
        };
        // SAFETY: 窗口表面不再是当前的以后才销毁；ANativeWindow 的引用是挂上时接过来的。
        unsafe {
            eglMakeCurrent(self.display, self.idle, self.idle, self.context);
            eglDestroySurface(self.display, window.surface);
            ANativeWindow_release(window.native);
        }
    }

    pub fn is_shown(&self) -> bool {
        self.shown.is_some()
    }

    /// mpv 有没有新画面要画。每次帧时钟来都要问一次。
    pub fn has_new_frame(&self) -> bool {
        // SAFETY: `render` 在渲染部分的整个生命周期内都有效。
        unsafe { (self.fns.update)(self.render) & sys::RENDER_UPDATE_FRAME != 0 }
    }

    /// 把 mpv 当前的画面画进 Surface 并显示出来。
    pub fn draw(&mut self) -> Result<(), String> {
        let Some(window) = &self.shown else {
            return Ok(());
        };
        let (mut width, mut height) = (0, 0);
        // SAFETY: 窗口表面存活，并且是当前的。
        unsafe {
            eglQuerySurface(self.display, window.surface, EGL_WIDTH, &mut width);
            eglQuerySurface(self.display, window.surface, EGL_HEIGHT, &mut height);
        }
        if width <= 0 || height <= 0 {
            return Ok(());
        }
        let mut target = sys::OpenglFbo {
            fbo: 0,
            w: width,
            h: height,
            internal_format: 0,
        };
        // 画进窗口本身（0 号帧缓冲）要上下翻转；绝不在渲染调用里等待。
        let mut flip: c_int = 1;
        let mut block: c_int = 0;
        let mut params = [
            sys::RenderParam {
                kind: sys::RENDER_PARAM_OPENGL_FBO,
                data: (&raw mut target).cast(),
            },
            sys::RenderParam {
                kind: sys::RENDER_PARAM_FLIP_Y,
                data: (&raw mut flip).cast(),
            },
            sys::RenderParam {
                kind: sys::RENDER_PARAM_BLOCK_FOR_TARGET_TIME,
                data: (&raw mut block).cast(),
            },
            sys::RenderParam {
                kind: sys::RENDER_PARAM_INVALID,
                data: std::ptr::null_mut(),
            },
        ];
        // SAFETY: `params` 以无效项结尾；上下文和窗口表面都是当前的。
        let code = unsafe { (self.fns.render)(self.render, params.as_mut_ptr()) };
        if code < 0 {
            return Err(format!(
                "a frame did not render: {}",
                self.fns.error_text(code)
            ));
        }
        // SAFETY: 同上。
        unsafe {
            if eglSwapBuffers(self.display, window.surface) == 0 {
                return Err(failed("eglSwapBuffers"));
            }
            (self.fns.report_swap)(self.render);
        }
        Ok(())
    }
}

impl Drop for Renderer {
    fn drop(&mut self) {
        self.detach();
        // SAFETY: 释放 mpv 的渲染上下文时上下文要是当前的（detach 后是离屏表面）；
        // 渲染上下文在它所属的 mpv 实例之前释放（由内核保证）。
        unsafe {
            (self.fns.free)(self.render);
            eglMakeCurrent(
                self.display,
                std::ptr::null_mut(),
                std::ptr::null_mut(),
                std::ptr::null_mut(),
            );
            eglDestroySurface(self.display, self.idle);
            eglDestroyContext(self.display, self.context);
            eglTerminate(self.display);
        }
    }
}
