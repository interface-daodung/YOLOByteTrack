# YOLOByteTrack - fake IP camera + AI conveyor counting dashboard
#
# Windows + GNU make. Every recipe runs PowerShell scripts in scripts/dev/.
# Typical flow:
#   make up       start RTSP camera + counting app + dashboard
#   make status   show live counters
#   make down     stop everything

PS      := powershell -NoProfile -ExecutionPolicy Bypass -File
MOTO_DATASET := 800
DASHBOARD_URL ?= http://127.0.0.1:8090/

.DEFAULT_GOAL := help
.PHONY: help setup models build up down stream serve status logs web onl ip-alias ip-alias-remove \
        paintline-view paintline-render \
        moto-dataset train-moto label-moto-video eval-moto clean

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
	@echo   make setup         Install/download everything needed (venv+hf, MediaMTX, video, models, build)
	@echo   make models        Pull ONNX models from Hugging Face via hf CLI (scripts/models.json / HF_REPO)
	@echo     make models ARGS="-Name yolox_s.onnx -Force"   pull one file and re-download it
	@echo     make models ARGS="-Status"                      show which model files are present
	@echo   make setup options: ARGS="-SkipModels -SkipVideo -SkipBuild -Training -Force"
	@echo.
	@echo   make build         Build the .NET app
	@echo   make stream        Start only the fake RTSP camera
	@echo   make serve         Start only the counting app + dashboard
	@echo   make ip-alias      Add 192.168.1.100 IP alias (needs admin/UAC)
	@echo   make ip-alias-remove  Remove the IP alias
	@echo.
	@echo   make paintline-view   Open 3D hanging paint-line studio to place camera
	@echo   make paintline-render Render data/paint_conveyor.mp4 for RTSP stream
	@echo   make moto-dataset  Generate the auto-labelled 11-class moto parts dataset from the 3D models
	@echo   make train-moto    Fine-tune YOLOX-S (11 classes) and export models/yoloSmoto.onnx
	@echo   make label-moto-video  Auto-label every frame of data/paint_conveyor.mp4 from the 3D scene
	@echo   make eval-moto     Score models/yoloSmoto.onnx on data/paint_conveyor.mp4
	@echo   make clean         Remove build output and runtime state
	@echo.

setup:
	$(PS) scripts/dev/setup.ps1 $(ARGS)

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
