//! Direct3D 11 部分：mpv 渲染所用的设备，以及显示画面的交换链：交给 XAML `SwapChainPanel`
//! 的合成交换链，或者直接画进一个窗口的交换链。

use crate::sys::{self, RenderFns};
use std::ffi::{c_int, c_void};
use windows::Win32::Foundation::{HMODULE, HWND};
use windows::Win32::Graphics::Direct3D::D3D_DRIVER_TYPE_HARDWARE;
use windows::Win32::Graphics::Direct3D11::{
    D3D11_CREATE_DEVICE_BGRA_SUPPORT, D3D11_CREATE_DEVICE_FLAG, D3D11_CREATE_DEVICE_VIDEO_SUPPORT,
    D3D11_SDK_VERSION, D3D11CreateDevice, ID3D11Device, ID3D11Texture2D,
};
use windows::Win32::Graphics::Dxgi::Common::{
    DXGI_ALPHA_MODE_IGNORE, DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_FORMAT_UNKNOWN, DXGI_SAMPLE_DESC,
};
use windows::Win32::Graphics::Dxgi::{
    DXGI_MATRIX_3X2_F, DXGI_PRESENT, DXGI_SCALING_STRETCH, DXGI_SWAP_CHAIN_DESC1,
    DXGI_SWAP_CHAIN_FLAG, DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL, DXGI_USAGE_RENDER_TARGET_OUTPUT,
    IDXGIDevice, IDXGIFactory2, IDXGIOutput, IDXGISwapChain1, IDXGISwapChain2,
};
use windows::core::Interface;

/// 供 mpv 使用的硬件设备：BGRA 用于交换链；驱动支持时启用视频支持，用于硬件解码。
pub fn create_device() -> Result<ID3D11Device, String> {
    let create = |flags: D3D11_CREATE_DEVICE_FLAG| {
        let mut device = None;
        // SAFETY: 每个输出指针要么有效，要么不传。
        unsafe {
            D3D11CreateDevice(
                None,
                D3D_DRIVER_TYPE_HARDWARE,
                HMODULE::default(),
                flags,
                None,
                D3D11_SDK_VERSION,
                Some(&mut device),
                None,
                None,
            )
        }
        .map(|()| device)
    };
    let device = create(D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT)
        .or_else(|_| create(D3D11_CREATE_DEVICE_BGRA_SUPPORT))
        .map_err(|error| format!("no Direct3D 11 device: {error}"))?;
    device.ok_or_else(|| "no Direct3D 11 device".to_string())
}

/// 设备的地址，用于 `mpv_d3d11_init_params`。
pub fn device_address(device: &ID3D11Device) -> *mut c_void {
    device.as_raw()
}

/// 界面交过来的 `ISwapChainPanelNative`：先是 `IUnknown`，然后是 `SetSwapChain`。
/// WinUI 3 和系统 XAML 给这个接口的标识符不同，但内存布局相同，所以按布局直接调用。
#[repr(C)]
struct PanelVtbl {
    query_interface: usize,
    add_ref: usize,
    release: usize,
    set_swap_chain: unsafe extern "system" fn(*mut c_void, *mut c_void) -> i32,
}

/// 显示画面的交换链。
pub struct Surface {
    chain: IDXGISwapChain1,
    width: u32,
    height: u32,
    /// 直接画进窗口：呈现时等垂直同步，免得画面撕裂。
    vsync: bool,
    /// 交给 XAML 面板的：面板按 DIP 摆，缓冲区按像素，要按显示缩放缩回去。
    panel: bool,
    scale: f64,
}

impl Surface {
    /// 为 `target` 创建 `width` × `height` 像素的交换链；界面在挂上期间保证它存活。
    /// `scale` 是显示缩放（像素 / DIP），只对 XAML 面板有用。交给面板的交换链还要由界面线程
    /// 用 [`bind_panel`] 设给面板。
    pub fn attach(
        device: &ID3D11Device,
        target: crate::Surface,
        width: u32,
        height: u32,
        scale: f64,
    ) -> Result<Self, String> {
        let (width, height) = (width.max(1), height.max(1));
        let describe = |error: windows::core::Error| format!("no swap chain: {error}");
        // SAFETY: 对一个存活设备的普通 COM 调用。
        let chain = unsafe {
            let factory: IDXGIFactory2 = device
                .cast::<IDXGIDevice>()
                .map_err(describe)?
                .GetAdapter()
                .map_err(describe)?
                .GetParent()
                .map_err(describe)?;
            let description = DXGI_SWAP_CHAIN_DESC1 {
                Width: width,
                Height: height,
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC {
                    Count: 1,
                    Quality: 0,
                },
                BufferUsage: DXGI_USAGE_RENDER_TARGET_OUTPUT,
                BufferCount: 2,
                Scaling: DXGI_SCALING_STRETCH,
                SwapEffect: DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL,
                AlphaMode: DXGI_ALPHA_MODE_IGNORE,
                ..Default::default()
            };
            match target {
                crate::Surface::SwapChainPanel(_) => factory
                    .CreateSwapChainForComposition(device, &description, None::<&IDXGIOutput>)
                    .map_err(describe)?,
                crate::Surface::Window(hwnd) => factory
                    .CreateSwapChainForHwnd(
                        device,
                        HWND(hwnd as *mut c_void),
                        &description,
                        None,
                        None::<&IDXGIOutput>,
                    )
                    .map_err(describe)?,
                crate::Surface::AndroidWindow(_) => {
                    return Err("an Android Surface cannot be shown on Windows".into());
                }
            }
        };
        let mut surface = Self {
            chain,
            width,
            height,
            vsync: matches!(target, crate::Surface::Window(_)),
            panel: matches!(target, crate::Surface::SwapChainPanel(_)),
            scale: 1.0,
        };
        surface.set_scale(scale);
        Ok(surface)
    }

    /// 面板按 DIP 摆放交换链，缓冲区却是像素：不缩回去的话，缩放 150% 时画面会大出面板。
    fn set_scale(&mut self, scale: f64) {
        let scale = if scale.is_finite() && scale > 0.0 {
            scale
        } else {
            1.0
        };
        if !self.panel || (scale - self.scale).abs() < 1e-6 {
            return;
        }
        let inverse = DXGI_MATRIX_3X2_F {
            _11: (1.0 / scale) as f32,
            _22: (1.0 / scale) as f32,
            ..Default::default()
        };
        // SAFETY: 对一个存活交换链的普通 COM 调用。设不上（系统太旧）就按原样显示。
        if let Ok(chain) = self.chain.cast::<IDXGISwapChain2>()
            && unsafe { chain.SetMatrixTransform(&inverse) }.is_ok()
        {
            self.scale = scale;
        }
    }

    /// 交换链本身，加过一次引用的裸指针：交给别的线程用 [`bind_panel`] 设给面板。
    pub fn chain_address(&self) -> usize {
        self.chain.clone().into_raw() as usize
    }

    /// 跟随视图的新尺寸和显示缩放。返回尺寸是否真的变了。
    pub fn resize(&mut self, width: u32, height: u32, scale: f64) -> Result<bool, String> {
        self.set_scale(scale);
        let (width, height) = (width.max(1), height.max(1));
        if (width, height) == (self.width, self.height) {
            return Ok(false);
        }
        // SAFETY: 两帧之间不持有任何后缓冲。
        unsafe {
            self.chain.ResizeBuffers(
                0,
                width,
                height,
                DXGI_FORMAT_UNKNOWN,
                DXGI_SWAP_CHAIN_FLAG(0),
            )
        }
        .map_err(|error| format!("the swap chain did not resize: {error}"))?;
        (self.width, self.height) = (width, height);
        Ok(true)
    }

    /// 下一帧要画进去的纹理。
    pub fn back_buffer(&self) -> Result<ID3D11Texture2D, String> {
        // SAFETY: 翻转模型交换链的 0 号缓冲就是当前的后缓冲。
        unsafe { self.chain.GetBuffer(0) }.map_err(|error| format!("no back buffer: {error}"))
    }

    /// 把画好的内容显示出来。XAML 的帧时钟已经按显示器节奏安排帧，所以交给面板的不等垂直同步；
    /// 直接画进窗口的等。
    pub fn present(&self) {
        // SAFETY: 普通 COM 调用。呈现失败（设备丢失）表现为画面定格；
        // 下一次挂上会创建新的交换链。
        let _ = unsafe { self.chain.Present(u32::from(self.vsync), DXGI_PRESENT(0)) };
    }
}

/// 把交换链（[`Surface::chain_address`] 给的，这里接过那次引用）设给 XAML 面板 `panel`
/// （它的 `ISwapChainPanelNative`）。WinUI 只许在面板的界面线程上设，所以由界面线程调用。
pub fn bind_panel(panel: u64, chain: usize) -> Result<(), String> {
    // SAFETY: `chain` 是 `chain_address` 交出的、加过引用的交换链，这里接过来，用完释放。
    let chain = unsafe { IDXGISwapChain1::from_raw(chain as *mut c_void) };
    let panel = panel as *mut *const PanelVtbl;
    // SAFETY: `panel` 是界面挂上时给的 `ISwapChainPanelNative`，在放开之前一直存活，
    // 而且这是在它的界面线程上。
    let result = unsafe { ((**panel).set_swap_chain)(panel.cast(), chain.as_raw()) };
    if result < 0 {
        return Err(format!(
            "the video view refused the swap chain (0x{result:08X})"
        ));
    }
    Ok(())
}

/// 纹理的地址，用于 `mpv_d3d11_fbo`。
fn texture_address(texture: &ID3D11Texture2D) -> *mut c_void {
    texture.as_raw()
}

/// mpv 的 Direct3D 11 渲染上下文，以及它正在画进的交换链。只在内核线程上用。
pub struct Renderer {
    fns: RenderFns,
    render: *mut sys::RenderContext,
    device: ID3D11Device,
    shown: Option<Surface>,
}

impl Renderer {
    /// 建设备，给已初始化的 mpv 实例 `handle` 建 Direct3D 11 渲染上下文。
    pub fn new(fns: RenderFns, handle: *mut sys::Handle) -> Result<Self, String> {
        let device = create_device()?;
        let mut init = sys::D3d11InitParams {
            device: device_address(&device),
        };
        let mut params = [
            sys::RenderParam {
                kind: sys::RENDER_PARAM_API_TYPE,
                data: sys::RENDER_API_TYPE_D3D11.as_ptr() as *mut c_void,
            },
            sys::RenderParam {
                kind: sys::RENDER_PARAM_D3D11_INIT_PARAMS,
                data: (&raw mut init).cast(),
            },
            sys::RenderParam {
                kind: sys::RENDER_PARAM_INVALID,
                data: std::ptr::null_mut(),
            },
        ];
        let mut render = std::ptr::null_mut();
        // SAFETY: `params` 以无效项结尾，它指向的所有内容在调用返回前都有效。
        let code = unsafe { (fns.create)(&mut render, handle, params.as_mut_ptr()) };
        if code < 0 {
            return Err(format!(
                "this libmpv has no Direct3D 11 renderer: {}",
                fns.error_text(code)
            ));
        }
        Ok(Self {
            fns,
            render,
            device,
            shown: None,
        })
    }

    /// 以后画进 `target`；先放开上一个。交给面板的，返回加过引用的交换链，由界面线程设给面板。
    pub fn attach(
        &mut self,
        target: crate::Surface,
        width: u32,
        height: u32,
        scale: f64,
    ) -> Result<Option<usize>, String> {
        self.shown = None;
        let surface = Surface::attach(&self.device, target, width, height, scale)?;
        let panel = matches!(target, crate::Surface::SwapChainPanel(_));
        let chain = panel.then(|| surface.chain_address());
        self.shown = Some(surface);
        Ok(chain)
    }

    /// 跟随表面的新尺寸和显示缩放；返回尺寸是否真的变了。
    pub fn resize(&mut self, width: u32, height: u32, scale: f64) -> Result<bool, String> {
        match &mut self.shown {
            Some(surface) => surface.resize(width, height, scale),
            None => Ok(false),
        }
    }

    pub fn detach(&mut self) {
        self.shown = None;
    }

    pub fn is_shown(&self) -> bool {
        self.shown.is_some()
    }

    /// mpv 有没有新画面要画。每次帧时钟来都要问一次。
    pub fn has_new_frame(&self) -> bool {
        // SAFETY: `render` 在渲染部分的整个生命周期内都有效。
        unsafe { (self.fns.update)(self.render) & sys::RENDER_UPDATE_FRAME != 0 }
    }

    /// 把 mpv 当前的画面画进交换链并显示出来。
    pub fn draw(&mut self) -> Result<(), String> {
        let Some(surface) = &self.shown else {
            return Ok(());
        };
        let texture = surface.back_buffer()?;
        let mut target = sys::D3d11Fbo {
            tex: texture_address(&texture),
        };
        // 绝不在渲染调用里等待：这个线程还要应答命令，而且帧时钟已经在安排帧的节奏。
        let mut block: c_int = 0;
        let mut params = [
            sys::RenderParam {
                kind: sys::RENDER_PARAM_D3D11_FBO,
                data: (&raw mut target).cast(),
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
        // SAFETY: `params` 以无效项结尾，纹理属于创建 mpv 时给它的那个设备，
        // 并且 mpv 不保留对它的引用。
        let code = unsafe { (self.fns.render)(self.render, params.as_mut_ptr()) };
        drop(texture);
        if code < 0 {
            return Err(format!(
                "a frame did not render: {}",
                self.fns.error_text(code)
            ));
        }
        surface.present();
        // SAFETY: 同上。
        unsafe { (self.fns.report_swap)(self.render) };
        Ok(())
    }
}

impl Drop for Renderer {
    fn drop(&mut self) {
        self.shown = None;
        // SAFETY: 渲染上下文在它所属的 mpv 实例之前释放（由内核保证），此后不再使用。
        unsafe { (self.fns.free)(self.render) };
    }
}
