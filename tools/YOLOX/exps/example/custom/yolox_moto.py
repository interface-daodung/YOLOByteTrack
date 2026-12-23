#!/usr/bin/env python3
# -*- coding:utf-8 -*-
# Fine-tune YOLOX-S (Apache 2.0) on the synthetic 11-class motorcycle parts
# dataset (tools/paintline3d/render_dataset.mjs), input 640x640.
import os
from pathlib import Path

from yolox.exp import Exp as MyExp


class Exp(MyExp):
    def __init__(self):
        super().__init__()
        self.depth = 0.33
        self.width = 0.50
        self.exp_name = "yolox_moto"

        repo_root = Path(__file__).resolve().parents[5]
        self.data_dir = str(repo_root / "data" / "yolox_moto_dataset")
        self.train_ann = "instances_train2017.json"
        self.val_ann = "instances_val2017.json"
        self.num_classes = 11

        # 640x640: the parts are small in the 1280x720 paint-line video
        # (median ~21 px at 640 input), so keep more detail than 416.
        self.input_size = (640, 640)
        self.test_size = (640, 640)
        self.multiscale_range = 0
        self.data_num_workers = 2

        self.max_epoch = 60
        self.warmup_epochs = 5
        self.no_aug_epochs = 8
        self.basic_lr_per_img = 0.01 / 64.0
        self.weight_decay = 5e-4
        self.momentum = 0.9
        self.ema = True
        self.seed = 42

        self.print_interval = 10
        self.eval_interval = 1
        self.save_history_ckpt = False
        self.output_dir = str(repo_root / "scripts" / "runs" / "yolox")

        # Augmentation. Horizontal flip stays OFF: a mirrored COVER_*_LH looks
        # like the RH part but would keep the LH label, poisoning exactly the
        # LH/RH distinction the model has to learn.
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
        # Keep 640x640 fixed on CPU training.
        return self.input_size
