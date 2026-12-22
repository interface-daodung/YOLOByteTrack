# YOLOByteTrack - fake IP camera + AI conveyor counting dashboard
#
# Windows + GNU make. Every recipe runs PowerShell scripts in scripts/dev/.
# Typical flow:
#   make up       start RTSP camera + counting app + dashboard
#   make status   show live counters
#   make down     stop everything

PS      := powershell -NoProfile -ExecutionPolicy Bypass -File
DATASET := 600
DASHBOARD_URL ?= http://127.0.0.1:8090/

.DEFAULT_GOAL := help
.PHONY: help setup models build up down stream serve status logs web ip-alias ip-alias-remove \
        train-dataset train-model render-video clean

help:
	@echo.
	@echo   YOLOByteTrack - fake Wi-Fi camera + counting dashboard
	@echo   ------------------------------------------------------
	@echo   make up            Start fake RTSP camera, AI counter and dashboard
	@echo   make down          Stop every demo process
	@echo   make status        Show processes, ports and live counters
	@echo   make web           Open the dashboard in the browser
	@echo   make logs          Follow the app + camera logs
	@echo.
	@echo   make setup         Install/download everything needed (venv+hf, MediaMTX, video, models, build)
	@echo   make models        Pull ONNX models from Hugging Face via hf CLI (scripts/models.json / HF_REPO)
	@echo     make models ARGS="-Name conveyor.onnx -Force"   pull one file and re-download it
	@echo     make models ARGS="-Status"                      show which model files are present
	@echo   make setup options: ARGS="-SkipModels -SkipVideo -SkipBuild -Training -Force"
	@echo.
	@echo   make build         Build the .NET app
	@echo   make stream        Start only the fake RTSP camera
	@echo   make serve         Start only the counting app + dashboard
	@echo   make ip-alias      Add 192.168.1.100 IP alias (needs admin/UAC)
	@echo   make ip-alias-remove  Remove the IP alias
	@echo.
	@echo   make train-dataset Generate a synthetic YOLO dataset from the 3D scene
	@echo   make train-model   Fine-tune YOLO11n and export models/conveyor.onnx
	@echo   make render-video  Re-render data/sample_conveyor.mp4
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

ip-alias:
	$(PS) scripts/dev/ip-alias.ps1

ip-alias-remove:
	$(PS) scripts/dev/ip-alias.ps1 -Remove

train-dataset:
	node tools/conveyor3d/render.mjs --dataset $(DATASET)

train-model:
	$(PS) scripts/dev/train-model.ps1

render-video:
	node tools/conveyor3d/render.mjs

clean:
	$(PS) scripts/dev/clean.ps1
