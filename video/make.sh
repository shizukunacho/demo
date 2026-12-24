#!/bin/bash
# 重新导出宣传片：改 promo.html 里的字幕或时间点后运行。需要 ffmpeg、Node + Playwright、Python + numpy、思源黑体（Noto Sans CJK SC）
set -e
cd "$(dirname "$0")"; T=$(mktemp -d); trap 'rm -rf "$T"' EXIT
mkdir -p "$T/site/assets/desktop" "$T/site/assets/fps"; cp promo.html "$T/site/"; cp assets/num.woff2 assets/main.png "$T/site/assets/"
for m in desktop fps; do ffmpeg -loglevel error -i assets/$m.mp4 -q:v 2 "$T/site/assets/$m/%04d.jpg"; done
node render.js "$T/site" "$T/out"; python3 music.py "$T/music.wav"
ffmpeg -y -loglevel error -framerate 60 -i "$T/out/%05d.jpg" -i "$T/music.wav" -c:v libx264 -preset medium -crf 18 -pix_fmt yuv420p \
  -vf "scale=in_range=pc:in_color_matrix=bt601:out_range=tv:out_color_matrix=bt709" -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 \
  -af "volume=-1.5dB,alimiter=limit=0.8:level=disabled" -ar 48000 -c:a aac -b:a 192k -movflags +faststart -shortest DPI-Finder.mp4
