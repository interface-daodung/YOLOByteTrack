#!/usr/bin/env python3
# -*- coding:utf-8 -*-
# YOLOX-S (Apache 2.0) on the 11-class motorcycle parts dataset at 416x416,
# for inference-speed comparison against YOLOX-Nano. Same architecture as
# yolox_moto.py (width 0.50, no depthwise), smaller input.
import os
from pathlib import Path

from yolox.exp import Exp as MyExp


class Exp(MyExp):
    def __init__(self):
        super().__init__()
        self.depth = 0.33
        self.width = 0.50
        self.exp_name = "yolox_moto_s416"

        repo_root = Path(__file__).resolve().parents[5]
        self.data_dir = str(repo_root / "data" / "yolox_moto_dataset")
        self.train_ann = "instances_train2017.json"
        self.val_ann = "instances_val2017.json"
        self.num_classes = 11

        self.input_size = (416, 416)
        self.test_size = (416, 416)
        self.multiscale_range = 0
        self.data_num_workers = 2

        self.max_epoch = 100
        self.warmup_epochs = 5
        self.no_aug_epochs = 10
        self.basic_lr_per_img = 0.01 / 64.0
        self.weight_decay = 5e-4
        self.momentum = 0.9
        self.ema = True
        self.seed = 42

        self.print_interval = 10
        # Chỉ eval + lưu checkpoint lịch sử tại epoch 50 và 100 (đỡ tốn thời gian eval trên CPU).
        self.eval_interval = 50
        self.save_history_ckpt = True
        self.output_dir = str(repo_root / "scripts" / "runs" / "yolox")

        self.mosaic_prob = 1.0
        self.mixup_prob = 0.3
        self.hsv_prob = 1.0
        self.flip_prob = 0.0
        self.degrees = 3.0
        self.translate = 0.08
        self.shear = 0.0
        self.mosaic_scale = (0.7, 1.3)

        self.test_conf = 0.01
        self.nmsthre = 0.65

    def random_resize(self, data_loader, epoch, rank, is_distributed):
        return self.input_size
