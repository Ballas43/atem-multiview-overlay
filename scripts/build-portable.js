const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');
const esbuild = require('esbuild');

const ROOT = path.resolve(__dirname, '..');
const BUILD_DIR = path.join(ROOT, 'build');
const RELEASE_DIR = path.join(ROOT, 'release');
const STAGE_DIR = path.join(BUILD_DIR, 'payload_stage');

const BUNDLE_CJS = path.join(BUILD_DIR, 'server.bundle.cjs');
const SEA_CONFIG = path.join(BUILD_DIR, 'sea-config.json');
const SERVER_EXE = path.join(STAGE_DIR, 'mvo-server.exe');
const PAYLOAD_ZIP = path.join(BUILD_DIR, 'payload.zip');
const ICON_ICO = path.join(BUILD_DIR, 'icon.ico');
const FINAL_EXE = path.join(RELEASE_DIR, 'ATEM-Multiview-Overlay.exe');

const CSC_PATH = 'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe';

function copyDir(src, dest) {
  fs.mkdirSync(dest, { recursive: true });
  for (const entry of fs.readdirSync(src, { withFileTypes: true })) {
    const srcPath = path.join(src, entry.name);
    const destPath = path.join(dest, entry.name);
    if (entry.isDirectory()) {
      copyDir(srcPath, destPath);
    } else {
      fs.copyFileSync(srcPath, destPath);
    }
  }
}

async function main() {
  fs.mkdirSync(BUILD_DIR, { recursive: true });
  fs.mkdirSync(RELEASE_DIR, { recursive: true });
  fs.rmSync(STAGE_DIR, { recursive: true, force: true });
  fs.mkdirSync(STAGE_DIR, { recursive: true });

  console.log('[1/5] Bundling server with esbuild...');
  await esbuild.build({
    entryPoints: [path.join(ROOT, 'src', 'server.ts')],
    bundle: true,
    platform: 'node',
    target: 'node22',
    format: 'cjs',
    outfile: BUNDLE_CJS,
    minify: true,
    logLevel: 'info',
    plugins: [
      {
        name: 'sea-compatibility-shims',
        setup(build) {
          // 1. atem-connection imports @julusian/freetype2 only for hardware bitmap label uploads (unused by MVO)
          build.onResolve({ filter: /^@julusian\/freetype2$/ }, () => ({
            path: '@julusian/freetype2',
            namespace: 'stub-native'
          }));
          build.onLoad({ filter: /.*/, namespace: 'stub-native' }, () => ({
            contents: 'module.exports = {};',
            loader: 'js'
          }));

          // 2. Replace threadedclass dynamic require.resolve('./atemSocketChild') with direct in-process AtemSocketChild for Node SEA
          const socketChildPath = path
            .join(ROOT, 'node_modules', 'atem-connection', 'dist', 'lib', 'atemSocketChild.js')
            .replace(/\\/g, '/');
          build.onResolve({ filter: /^threadedclass$/ }, () => ({
            path: 'threadedclass',
            namespace: 'sea-threadedclass'
          }));
          build.onLoad({ filter: /.*/, namespace: 'sea-threadedclass' }, () => ({
            resolveDir: ROOT,
            contents: `
              const { AtemSocketChild } = require(${JSON.stringify(socketChildPath)});
              exports.threadedClass = async (_modPath, exportName, ctorArgs) => {
                if (exportName === 'AtemSocketChild') {
                  return new AtemSocketChild(...(ctorArgs || []));
                }
                throw new Error('Unsupported threadedClass export: ' + exportName);
              };
              exports.ThreadedClassManager = {
                onEvent: () => ({ stop: () => {} }),
                destroy: async (inst) => {
                  if (inst && typeof inst.disconnect === 'function') {
                    await inst.disconnect();
                  }
                }
              };
            `,
            loader: 'js'
          }));
        }
      }
    ]
  });

  console.log('[2/5] Building Node.js Single Executable Application (SEA)...');
  const seaConfig = {
    main: BUNDLE_CJS,
    output: SERVER_EXE,
    disableExperimentalSEAWarning: true,
    useCodeCache: true
  };
  fs.writeFileSync(SEA_CONFIG, JSON.stringify(seaConfig, null, 2), 'utf-8');
  execFileSync(process.execPath, [`--build-sea=${SEA_CONFIG}`], {
    cwd: ROOT,
    stdio: 'inherit'
  });

  console.log('[3/5] Staging public/ assets + socket.io client and compressing payload.zip...');
  copyDir(path.join(ROOT, 'public'), path.join(STAGE_DIR, 'public'));
  const vendorDir = path.join(STAGE_DIR, 'public', 'vendor');
  fs.mkdirSync(vendorDir, { recursive: true });
  fs.copyFileSync(
    path.join(ROOT, 'node_modules', 'socket.io', 'client-dist', 'socket.io.min.js'),
    path.join(vendorDir, 'socket.io.js')
  );
  if (fs.existsSync(PAYLOAD_ZIP)) fs.unlinkSync(PAYLOAD_ZIP);

  // Use PowerShell .NET ZipFile for maximum compression (Optimal)
  execFileSync(
    'powershell',
    [
      '-NoProfile',
      '-Command',
      `Add-Type -AssemblyName System.IO.Compression.FileSystem; [System.IO.Compression.ZipFile]::CreateFromDirectory('${STAGE_DIR}', '${PAYLOAD_ZIP}', [System.IO.Compression.CompressionLevel]::Optimal, $false)`
    ],
    { stdio: 'inherit' }
  );

  console.log('[4/5] Generating compact 256x256 icon.ico...');
  const logoSrc = path.join(ROOT, 'public', 'media', 'logo_icon.png');
  const iconPng256 = path.join(BUILD_DIR, 'icon_256.png');
  execFileSync(
    'powershell',
    [
      '-NoProfile',
      '-Command',
      `Add-Type -AssemblyName System.Drawing; $src=[System.Drawing.Image]::FromFile('${logoSrc}'); $bmp=New-Object System.Drawing.Bitmap(256,256); $g=[System.Drawing.Graphics]::FromImage($bmp); $g.InterpolationMode=[System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic; $g.DrawImage($src,0,0,256,256); $bmp.Save('${iconPng256}',[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose(); $src.Dispose()`
    ],
    { stdio: 'inherit' }
  );
  const png = fs.readFileSync(iconPng256);
  const header = Buffer.alloc(22);
  header.writeUInt16LE(0, 0);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(1, 4);
  header.writeUInt8(0, 6);
  header.writeUInt8(0, 7);
  header.writeUInt8(0, 8);
  header.writeUInt8(0, 9);
  header.writeUInt16LE(1, 10);
  header.writeUInt16LE(32, 12);
  header.writeUInt32LE(png.length, 14);
  header.writeUInt32LE(22, 18);
  fs.writeFileSync(ICON_ICO, Buffer.concat([header, png]));

  console.log('[5/5] Compiling native Windows GUI launcher with csc.exe...');
  if (!fs.existsSync(CSC_PATH)) {
    throw new Error(`csc.exe not found at ${CSC_PATH}`);
  }
  execFileSync(
    CSC_PATH,
    [
      '/nologo',
      '/target:winexe',
      '/optimize+',
      '/platform:x64',
      `/out:${FINAL_EXE}`,
      `/win32icon:${ICON_ICO}`,
      `/resource:${PAYLOAD_ZIP},MvoPayload.zip`,
      `/resource:${iconPng256},AppLogo.png`,
      '/r:System.Windows.Forms.dll',
      '/r:System.Drawing.dll',
      '/r:System.IO.Compression.dll',
      '/r:System.IO.Compression.FileSystem.dll',
      path.join(ROOT, 'launcher', 'MvoLauncher.cs')
    ],
    { cwd: ROOT, stdio: 'inherit' }
  );

  const sizeMb = (fs.statSync(FINAL_EXE).size / (1024 * 1024)).toFixed(2);
  console.log(`\nSUCCESS! Built portable executable: ${FINAL_EXE} (${sizeMb} MB)`);
}

main().catch((err) => {
  console.error('[Build Portable] Failed:', err);
  process.exit(1);
});
