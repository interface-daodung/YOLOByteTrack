#!/usr/bin/env python3
# -*- coding:utf-8 -*-
"""YOLOX-Tiny experiment config for single-class rounded_bottle (V.Rohto Cool).

50 epochs, 416x416 input, trained from yolox_tiny.pth pretrained weights.
"""
from pathlib import Path
from yolox.exp import Exp as MyExp


class Exp(MyExp):
    def __init__(self):
        super().__init__()
        self.depth = 0.33
        self.width = 0.375
        self.exp_name = "yolox_tiny_bottle_50e"

        repo_root = Path(__file__).resolve().parents[5]
        self.data_dir = str(repo_root / "data" / "yolox_bottle_dataset")
        self.train_ann = "instances_train2017.json"
        self.val_ann = "instances_val2017.json"
        self.num_classes = 1

        self.input_size = (416, 416)
        self.test_size = (416, 416)
        self.multiscale_range = 0
        self.data_num_workers = 2

        self.max_epoch = 50
        self.warmup_epochs = 3
        self.no_aug_epochs = 10
        self.basic_lr_per_img = 0.01 / 64.0
        self.min_lr_ratio = 0.05
        self.weight_decay = 5e-4
        self.momentum = 0.9
        self.ema = True
        self.seed = 20261226

        self.print_interval = 10
        self.eval_interval = 5
        self.save_history_ckpt = False
        self.output_dir = str(repo_root / "scripts" / "runs" / "yolox_bottle")

        self.mosaic_prob = 0.8
        self.mixup_prob = 0.15
        self.enable_mixup = True
        self.hsv_prob = 0.8
        self.flip_prob = 0.5  # single symmetric-like product class
        self.degrees = 8.0
        self.translate = 0.08
        self.shear = 0.0
        self.mosaic_scale = (0.7, 1.3)
        self.test_conf = 0.01
        self.nmsthre = 0.65

    def random_resize(self, data_loader, epoch, rank, is_distributed):
        return self.input_size
