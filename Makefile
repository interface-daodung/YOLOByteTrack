# YOLOByteTrack - fake IP camera + AI conveyor counting dashboard
#
# Windows + GNU make. Every recipe runs PowerShell scripts in scripts/dev/.
# Typical flow:
#   make up       start RTSP camera + counting app + dashboard
#   make status   show live counters
#   make down     stop everything

PS      := powershell -NoProfile -ExecutionPolicy Bypass -File
MOTO_DATASET := 800
CAM_CHUNKS ?= 2
RENDER_2CAM_ARGS ?= --width 1280 --height 720 --quality ultra --ss 1.5 --finish metallic --palette cream --fps 30 --speed 0.0225 --cq 23 --out data/paint_conveyor_real.mp4
DASHBOARD_URL ?= http://127.0.0.1:8090/

.DEFAULT_GOAL := help
.PHONY: help setup models build up down stream serve status logs web onl ip-alias ip-alias-remove \
        paintline-view paintline-render paintline-render-2cam \
        moto-dataset train-moto label-moto-video eval-moto clean cls

help:
	@echo.
	@echo   YOLOByteTrack - fake Wi-Fi camera + counting dashboard
	@echo   ------------------------------------------------------
	@echo   make up            Start fake RTSP camera, AI counter and dashboard
	@echo   make down          Stop every demo process
	@echo   make status        Show processes, ports and live counters
	@echo   make web           Open the dashboard in the browser
	@echo   make onl           Public HTTPS tunnel to dashboard only (RTSP stays local)
	@echo   make logs          Follow the app + camera logs
	@echo.
	@echo   make setup         Reinstall libraries/tools (venv+training deps, npm, MediaMTX); does not render video
	@echo   make models        Pull ONNX models from Hugging Face via hf CLI (scripts/models.json / HF_REPO)
	@echo     make models ARGS="-Name yolox_s.onnx -Force"   pull one file and re-download it
	@echo     make models ARGS="-Status"                      show which model files are present
	@echo   make setup options: ARGS="-SkipModels -SkipBuild -Force"
	@echo.
	@echo   make build         Build the .NET app
	@echo   make stream        Start only the fake RTSP camera
	@echo   make serve         Start only the counting app + dashboard
	@echo   make ip-alias      Add 192.168.1.100 IP alias (needs admin/UAC)
	@echo   make ip-alias-remove  Remove the IP alias
	@echo.
	@echo   make paintline-view   Open 3D hanging paint-line studio to place camera
	@echo   make paintline-render Render data/paint_conveyor.mp4 for RTSP stream
	@echo   make paintline-render-2cam  Render data/paint_conveyor_real_cam1.mp4 + cam2.mp4 (2 RTSP streams)
	@echo   make moto-dataset  Generate the auto-labelled 11-class moto parts dataset from the 3D models
	@echo   make train-moto    Fine-tune YOLOX-S (11 classes) and export models/yoloSmoto.onnx
	@echo   make label-moto-video  Auto-label every frame of data/paint_conveyor.mp4 from the 3D scene
	@echo   make eval-moto     Score models/yoloSmoto.onnx on data/paint_conveyor.mp4
	@echo   make clean         Remove build output and runtime state
	@echo   make cls           Remove recreatable datasets/videos, libraries, venv and build output
	@echo.

setup:
	$(PS) scripts/dev/setup.ps1 -Training -SkipVideo $(ARGS)

models:
	$(PS) scripts/dev/get-models.ps1 $(ARGS)

build:
	$(PS) scripts/dev/build.ps1

up:
	$(PS) scripts/dev/up.ps1 -DashboardUrl "$(DASHBOARD_URL)"

stream:
	$(PS) scripts/dev/start-stream.ps1

serve:
	$(PS) scripts/dev/start-serve.ps1 -DashboardUrl "$(DASHBOARD_URL)"

down:
	$(PS) scripts/dev/down.ps1

status:
	$(PS) scripts/dev/status.ps1

logs:
	$(PS) scripts/dev/logs.ps1

web:
	$(PS) scripts/dev/open-dashboard.ps1

onl:
	$(PS) scripts/dev/online.ps1 -DashboardUrl "$(DASHBOARD_URL)"

ip-alias:
	$(PS) scripts/dev/ip-alias.ps1

ip-alias-remove:
	$(PS) scripts/dev/ip-alias.ps1 -Remove

paintline-view:
	node tools/paintline3d/render.mjs --serve 8095

paintline-render:
	node tools/paintline3d/render.mjs

paintline-render-2cam:
	node tools/paintline3d/render_parallel.mjs --two-cam --chunks-per-cam $(CAM_CHUNKS) $(ARGS) $(RENDER_2CAM_ARGS)

moto-dataset:
	node tools/paintline3d/render_dataset.mjs --count $(MOTO_DATASET)

train-moto:
	$(PS) scripts/dev/train-yolox-moto.ps1 $(ARGS)

label-moto-video:
	node tools/paintline3d/label_video.mjs

eval-moto:
	scripts/.venv/Scripts/python.exe scripts/eval_moto_video.py --onnx models/yoloSmoto.onnx --video data/paint_conveyor.mp4 --labels data/moto_video_labels.json

clean:
	$(PS) scripts/dev/clean.ps1

cls:
	$(PS) scripts/dev/clean-rebuildable.ps1
