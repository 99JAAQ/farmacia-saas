// Records the demo tour in Spanish and English and converts each recording to MP4 (H.264, plays everywhere).
// Needs the app running with the demo on: DEMO_ENABLED=true docker compose --profile app up -d --build
// and ffmpeg on the PATH. Before each language, video/reset-demo.sh starts the demo's day over (each recording sells
// and reviews the discrepancy). Output: video/out/farmacia-demo-es.mp4 and video/out/farmacia-demo-en.mp4.
import { spawnSync } from 'node:child_process'
import { readdirSync, rmSync, statSync } from 'node:fs'
import { join } from 'node:path'

const languages = process.argv.slice(2).length ? process.argv.slice(2) : ['es', 'en']

for (const lang of languages) {
  const dir = join('video', 'out', lang)
  rmSync(dir, { recursive: true, force: true })

  const reset = spawnSync('bash', ['video/reset-demo.sh'], { stdio: 'inherit' })
  if (reset.status !== 0) process.exit(reset.status ?? 1)

  const recorded = spawnSync('npx', ['playwright', 'test', '-c', 'playwright.video.config.ts'], {
    stdio: 'inherit', shell: true, env: { ...process.env, VIDEO_LANG: lang },
  })
  if (recorded.status !== 0) process.exit(recorded.status ?? 1)

  const webm = readdirSync(dir).filter((f) => f.endsWith('.webm'))
    .map((f) => join(dir, f)).sort((a, b) => statSync(b).mtimeMs - statSync(a).mtimeMs)[0]
  const mp4 = join('video', 'out', `farmacia-demo-${lang}.mp4`)
  const converted = spawnSync('ffmpeg', [
    '-y', '-loglevel', 'error', '-i', webm,
    '-c:v', 'libx264', '-preset', 'slow', '-crf', '24', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', '-an', mp4,
  ], { stdio: 'inherit' })
  if (converted.status !== 0) process.exit(converted.status ?? 1)
  console.log(`${mp4}: ${(statSync(mp4).size / 1024 / 1024).toFixed(1)} MB`)
}
