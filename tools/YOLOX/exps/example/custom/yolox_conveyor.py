#!/usr/bin/env python3
# -*- coding:utf-8 -*-
# Fine-tune YOLOX-S (Apache 2.0) on data/dataset (1 class: product), input 416x416.
import os
from pathlib import Path

from yolox.exp import Exp as MyExp


class Exp(MyExp):
    def __init__(self):
        super().__init__()
        self.depth = 0.33
        self.width = 0.50
        self.exp_name = "yolox_conveyor"

        repo_root = Path(__file__).resolve().parents[5]
        self.data_dir = str(repo_root / "data" / "yolox_dataset")
        self.train_ann = "instances_train2017.json"
        self.val_ann = "instances_val2017.json"
        self.num_classes = 1

        # 416x416: nhanh hơn ~2.4x so với 640 trên CPU
        self.input_size = (416, 416)
        self.test_size = (416, 416)
        self.multiscale_range = 0
        self.data_num_workers = 2

        # 50 epoch cho dataset nhỏ (540 train / 60 val)
        self.max_epoch = 50
        self.warmup_epochs = 3
        self.no_aug_epochs = 5
        self.basic_lr_per_img = 0.01 / 64.0
        self.weight_decay = 5e-4
        self.momentum = 0.9
        self.ema = True
        self.seed = 42

        # log / eval / lưu checkpoint
        self.print_interval = 5
        self.eval_interval = 1
        self.save_history_ckpt = False
        self.output_dir = str(repo_root / "scripts" / "runs" / "yolox")

        # augmentation
        self.mosaic_prob = 1.0
        self.mixup_prob = 0.5
        self.hsv_prob = 1.0
        self.flip_prob = 0.5
        self.degrees = 5.0
        self.translate = 0.1
        self.shear = 0.0

        # eval / test
        self.test_conf = 0.01
        self.nmsthre = 0.65

    def random_resize(self, data_loader, epoch, rank, is_distributed):
        # Giữ cố định 416x416 khi train CPU (tránh multiscale làm chậm/không ổn định).
        return self.input_size
