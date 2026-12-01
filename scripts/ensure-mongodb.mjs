import { spawn } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRoot = path.resolve(__dirname, '..');

function readMongoUriFromEnv() {
  if (process.env.MONGODB_URI) {
    return process.env.MONGODB_URI.trim();
  }

  const envPath = path.join(repoRoot, '.env');
  if (fs.existsSync(envPath)) {
    const lines = fs.readFileSync(envPath, 'utf8').split(/\r?\n/);
    for (const raw of lines) {
      const line = raw.trim();
      if (!line || line.startsWith('#')) continue;
      const eq = line.indexOf('=');
      if (eq <= 0) continue;
      const key = line.slice(0, eq).trim();
      if (key === 'MONGODB_URI') {
        const val = line.slice(eq + 1).trim().replace(/^["']|["']$/g, '');
        if (val) return val;
      }
    }
  }

  return 'mongodb://127.0.0.1:27017/caterpillar-tracker';
}

function parseLocalHostAndPort(uri) {
  if (uri.startsWith('mongodb+srv://')) return null;
  try {
    const normalized = uri.replace(/^mongodb:\/\//i, 'http://');
    const parsed = new URL(normalized);
    const host = parsed.hostname;
    const port = parsed.port ? Number(parsed.port) : 27017;
    if (host === '127.0.0.1' || host === 'localhost') {
      return { host, port };
    }
  } catch {
    return null;
  }
  return null;
}

function isPortOpen(host, port, timeoutMs = 400) {
  return new Promise((resolve) => {
    const socket = new net.Socket();
    let settled = false;
    const finish = (ok) => {
      if (settled) return;
      settled = true;
      socket.destroy();
      resolve(ok);
    };
    socket.setTimeout(timeoutMs);
    socket.once('connect', () => finish(true));
    socket.once('timeout', () => finish(false));
    socket.once('error', () => finish(false));
    socket.connect(port, host);
  });
}

function findMongodExecutable() {
  const candidates = [];

  if (process.platform === 'win32') {
    const programFiles = process.env.ProgramFiles || 'C:\\Program Files';
    const mongoRoot = path.join(programFiles, 'MongoDB', 'Server');
    if (fs.existsSync(mongoRoot)) {
      for (const ver of fs.readdirSync(mongoRoot).sort().reverse()) {
        candidates.push(path.join(mongoRoot, ver, 'bin', 'mongod.exe'));
      }
    }

    const cacheDir = path.join(os.homedir(), '.cache', 'mongodb-binaries');
    if (fs.existsSync(cacheDir)) {
      const exes = fs.readdirSync(cacheDir)
        .filter((f) => f.startsWith('mongod') && f.endsWith('.exe'))
        .sort()
        .reverse();
      for (const exe of exes) {
        candidates.push(path.join(cacheDir, exe));
      }
    }
  } else {
    candidates.push('/usr/bin/mongod', '/usr/local/bin/mongod', '/opt/homebrew/bin/mongod');
  }

  for (const c of candidates) {
    if (fs.existsSync(c)) {
      return c;
    }
  }

  return null;
}

async function main() {
  const uri = readMongoUriFromEnv();
  const target = parseLocalHostAndPort(uri);
  if (!target) {
    console.log('[MongoDB] Remote MONGODB_URI configured; skipping local mongod check.');
    return;
  }

  if (await isPortOpen(target.host, target.port)) {
    console.log(`[MongoDB] Live daemon ready on ${target.host}:${target.port}.`);
    return;
  }

  const mongodExe = findMongodExecutable();
  if (!mongodExe) {
    console.warn('[MongoDB] Local mongod binary not found; backend will use in-memory fallback.');
    return;
  }

  const dbPath = path.join(repoRoot, 'data', 'mongodb');
  fs.mkdirSync(dbPath, { recursive: true });
  const logPath = path.join(dbPath, 'mongod.log');

  console.log(`[MongoDB] Starting persistent local mongod (${path.basename(mongodExe)}) at ${dbPath}...`);
  const child = spawn(
    mongodExe,
    [
      '--dbpath', dbPath,
      '--logpath', logPath,
      '--port', String(target.port),
      '--bind_ip', target.host
    ],
    {
      detached: true,
      stdio: 'ignore',
      windowsHide: true
    }
  );
  child.unref();

  for (let i = 0; i < 25; i++) {
    if (await isPortOpen(target.host, target.port, 300)) {
      console.log(`[MongoDB] Persistent daemon started on ${target.host}:${target.port}.`);
      return;
    }
    await new Promise((r) => setTimeout(r, 300));
  }

  console.warn(`[MongoDB] Timed out waiting for ${target.host}:${target.port}; backend may use fallback.`);
}

main().catch((err) => {
  console.warn('[MongoDB] Startup helper warning:', err.message);
});
