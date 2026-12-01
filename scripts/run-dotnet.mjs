import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

function resolveDotnetExecutable() {
  const probe = spawnSync('dotnet', ['--version'], { stdio: 'ignore', shell: false });
  if (probe.status === 0) {
    return 'dotnet';
  }

  const exeName = process.platform === 'win32' ? 'dotnet.exe' : 'dotnet';
  const candidates = [
    path.join(os.homedir(), '.dotnet', exeName),
    ...(process.platform === 'win32'
      ? ['C:\\Program Files\\dotnet\\dotnet.exe']
      : ['/usr/local/share/dotnet/dotnet', '/usr/share/dotnet/dotnet'])
  ];

  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      return candidate;
    }
  }

  console.error('Error: .NET 10 SDK (dotnet) not found on PATH or in ~/.dotnet.');
  process.exit(1);
}

const dotnetExe = resolveDotnetExecutable();
const args = process.argv.slice(2);
const child = spawn(dotnetExe, args, { stdio: 'inherit', shell: false });

for (const sig of ['SIGINT', 'SIGTERM']) {
  process.on(sig, () => {
    if (!child.killed) {
      child.kill(sig);
    }
  });
}

child.on('error', (err) => {
  console.error(err.message);
  process.exit(1);
});

child.on('exit', (code, signal) => {
  if (signal) {
    process.kill(process.pid, signal);
    return;
  }
  process.exit(code ?? 1);
});
