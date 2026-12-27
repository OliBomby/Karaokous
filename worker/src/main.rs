//! An isolated instance of the Performous separator. The C# host validates
//! downloads, handles codecs and owns cancellation. Only stereo f32 PCM
//! crosses the process boundary, never transformer activations.
mod mdx;
mod model;
mod roformer;

use std::fs::File;
use std::io::{BufReader, BufWriter, Read, Write};
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::thread;

const RATE: u32 = 44_100;
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum OffVocalModel {
    Mdx,
    BsRoformer,
}

#[derive(Default)]
struct DecoderStop(Arc<AtomicBool>);

impl DecoderStop {
    fn stopped(&self) -> bool {
        self.0.load(Ordering::Relaxed)
    }

    // The host holds our stdin pipe open. If it exits unexpectedly, stop
    // processing even when the next audio window is several seconds away.
    fn watch_host(&self) {
        let signal = self.0.clone();
        thread::spawn(move || {
            let _ = std::io::stdin().read(&mut [0u8]);
            signal.store(true, Ordering::Relaxed);
        });
    }
}
fn available_threads() -> usize {
    let available = thread::available_parallelism().map_or(1, usize::from);
    #[cfg(windows)]
    {
        // Rust can report the whole machine even with a process affinity mask.
        use windows_sys::Win32::System::Threading::{GetCurrentProcess, GetProcessAffinityMask};
        let (mut process, mut system) = (0, 0);
        // SAFETY: Both masks are writable and the pseudo-handle is for this process.
        #[allow(unsafe_code)]
        let ok = unsafe { GetProcessAffinityMask(GetCurrentProcess(), &mut process, &mut system) };
        if ok != 0 && process != 0 {
            return available.min(process.count_ones() as usize);
        }
    }
    available
}

// Leave one thread per four for playback. On small CPUs rounding up avoids
// falling back to single-threaded inference when two threads are available.
fn inference_threads(available: usize, limit: usize) -> usize {
    (available - available / 4).clamp(1, limit)
}

fn init(runtime: &Path) -> Result<()> {
    let environment = ort::init_from(runtime)?;
    let pool = ort::environment::GlobalThreadPoolOptions::default()
        .with_intra_threads((available_threads() / 2).clamp(1, 4))?
        .with_inter_threads(1)?
        .with_spin_control(false)?;
    environment.with_global_thread_pool(pool).commit();
    Ok(())
}

#[cfg(test)]
fn test_model(kind: OffVocalModel) -> Result<PathBuf> {
    let dir = PathBuf::from(std::env::var_os("KARAOKOUS_TEST_MODELS").ok_or("Set KARAOKOUS_TEST_MODELS")?);
    let dll = format!(
        "{}onnxruntime{}",
        std::env::consts::DLL_PREFIX,
        std::env::consts::DLL_SUFFIX
    );
    let library = std::env::var_os("ORT_DYLIB_PATH")
        .map(PathBuf::from)
        .unwrap_or_else(|| dir.join(dll));
    init(&library)?;
    Ok(dir.join(match kind {
        OffVocalModel::Mdx => "UVR-MDX-NET-Inst_HQ_3.onnx",
        OffVocalModel::BsRoformer => "bs_roformer_ep317.onnx",
    }))
}

fn main() -> Result<()> {
    let mut args = std::env::args_os().skip(1);
    let kind = match args.next().and_then(|s| s.into_string().ok()).as_deref() {
        Some("mdx") => OffVocalModel::Mdx,
        Some("roformer") => OffVocalModel::BsRoformer,
        _ => return Err("Run Karaokous --separate with a chart".into()),
    };
    let mut path = || args.next().map(PathBuf::from).ok_or("Missing path");
    let (library, weights, input, output) = (path()?, path()?, path()?, path()?);
    let gpu_only = args.next().as_deref() == Some(std::ffi::OsStr::new("--require-gpu"));
    let stop = DecoderStop::default();
    stop.watch_host();
    // Load the verified redistributable before Windows can choose a
    // different DirectML version from the system search path.
    #[cfg(windows)]
    let _directml = {
        let path = library.with_file_name("DirectML.dll");
        if path.is_file() {
            // SAFETY: the C# host has verified the library or was explicitly
            // given a trusted runtime directory. Keep it loaded through inference.
            Some(unsafe { libloading::Library::new(path)? })
        } else {
            None
        }
    };
    init(&library)?;
    let mut model = model::Model::open(weights, kind, &stop, gpu_only)?;

    let source = File::open(input)?;
    let size = source.metadata()?.len();
    if size == 0 || size % 8 != 0 {
        return Err("Expected nonempty stereo float audio".into());
    }
    let mut source = BufReader::new(source);
    let mut destination = BufWriter::new(File::create(output)?);
    let mut written = 0u64;
    let gain = if kind == OffVocalModel::Mdx { 1.022 } else { 1.0 };
    let mut write = |samples: &[f32]| -> Result<()> {
        for &sample in samples {
            destination.write_all(&(sample * gain).to_le_bytes())?;
        }
        written += samples.len() as u64 * 4;
        println!("{}%", 100 * written / size);
        Ok(())
    };
    let mut predict = |data: &mut [f32]| model.predict(data, &stop);
    type Push<'a> = Box<dyn FnMut(&[f32]) -> Result<()> + 'a>;
    let mut push: Push<'_> = match kind {
        OffVocalModel::Mdx => {
            let mut mdx = mdx::Separator::new();
            Box::new(move |block| mdx.push(block, &mut predict, &mut write))
        }
        OffVocalModel::BsRoformer => {
            let mut bs = roformer::Separator::new();
            Box::new(move |block| bs.push(block, &mut predict, &mut write))
        }
    };
    let mut bytes = vec![0u8; 32768 * 8];
    let mut samples = vec![0f32; bytes.len() / 4];
    let mut left = size;
    while left != 0 {
        let length = left.min(bytes.len() as u64) as usize;
        source.read_exact(&mut bytes[..length])?;
        for (value, chunk) in samples.iter_mut().zip(bytes[..length].as_chunks::<4>().0) {
            *value = f32::from_le_bytes(*chunk);
        }
        push(&samples[..length / 4])?;
        left -= length as u64;
    }
    push(&[])?;
    drop(push);
    destination.flush()?;
    if written != size || stop.stopped() {
        return Err("Incomplete separation".into());
    }
    Ok(())
}
