#!/usr/bin/env python3
# -*- coding:utf-8 -*-
from pathlib import Path
import torch.nn as nn
from yolox.exp import Exp as MyExp

class Exp(MyExp):
    def __init__(self):
        super().__init__()
        self.depth = 0.33
        self.width = 0.25
        self.exp_name = "bench_yolox_nano_20e"

        repo_root = Path(__file__).resolve().parents[5]
        self.data_dir = str(repo_root / "data" / "coco_2cam_balanced")
        self.train_ann = "instances_train2017.json"
        self.val_ann = "instances_val2017.json"
        self.num_classes = 11

        self.input_size = (416, 416)
        self.test_size = (416, 416)
        self.multiscale_range = 0
        self.data_num_workers = 2

        self.max_epoch = 20
        self.warmup_epochs = 2
        self.no_aug_epochs = 4
        self.basic_lr_per_img = 0.01 / 64.0
        self.weight_decay = 5e-4
        self.momentum = 0.9
        self.ema = True
        self.seed = 42

        self.print_interval = 10
        self.eval_interval = 5
        self.save_history_ckpt = False
        self.output_dir = str(repo_root / "scripts" / "runs" / "bench_2cam")

        self.mosaic_prob = 0.8
        self.mixup_prob = 0.2
        self.hsv_prob = 1.0
        self.flip_prob = 0.0  # OFF: preserve LH vs RH
        self.degrees = 2.0
        self.translate = 0.06
        self.shear = 0.0
        self.mosaic_scale = (0.8, 1.2)
        self.test_conf = 0.01
        self.nmsthre = 0.65

    def get_model(self, sublinear=False):
        def init_yolo(M):
            for m in M.modules():
                if isinstance(m, nn.BatchNorm2d):
                    m.eps = 1e-3
                    m.momentum = 0.03
        if "model" not in self.__dict__:
            from yolox.models import YOLOX, YOLOPAFPN, YOLOXHead
            in_channels = [256, 512, 1024]
            backbone = YOLOPAFPN(self.depth, self.width, in_channels=in_channels, depthwise=True)
            head = YOLOXHead(self.num_classes, self.width, in_channels=in_channels, depthwise=True)
            self.model = YOLOX(backbone, head)
        self.model.apply(init_yolo)
        self.model.head.initialize_biases(1e-2)
        return self.model

    def random_resize(self, data_loader, epoch, rank, is_distributed):
        return self.input_size
