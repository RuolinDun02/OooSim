#!/usr/bin/env python3
"""Rebuild the SparseOcc DAIR-V2X-SPD KITTI-style dataset.

This script orchestrates the existing DAIR-V2X SPD-to-KITTI converter and
mmdetection3d KITTI data-preparation script. It is intentionally conservative:
it does not remove an existing target unless --overwrite is passed.
"""

from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path


def run(cmd: list[str], cwd: Path | None = None, dry_run: bool = False) -> None:
    printable = " ".join(str(x) for x in cmd)
    prefix = f"(cd {cwd} && ) " if cwd else ""
    print(f"[cmd] {prefix}{printable}")
    if not dry_run:
        subprocess.run(cmd, cwd=str(cwd) if cwd else None, check=True)


def copy_tree(src: Path, dst: Path, dry_run: bool = False) -> None:
    print(f"[copy] {src} -> {dst}")
    if dry_run:
        return
    if not src.exists():
        print(f"[warn] missing optional source: {src}")
        return
    if dst.exists():
        shutil.rmtree(dst)
    shutil.copytree(src, dst)


def copy_file(src: Path, dst: Path, dry_run: bool = False) -> None:
    print(f"[copy] {src} -> {dst}")
    if dry_run:
        return
    if not src.exists():
        print(f"[warn] missing optional source: {src}")
        return
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(src, dst)


def require(path: Path, what: str) -> None:
    if not path.exists():
        raise FileNotFoundError(f"Missing {what}: {path}")


def convert_side(
    *,
    dair_root: Path,
    source_root: Path,
    target_root: Path,
    split_path: Path,
    sensor_view: str,
    label_type: str,
    no_classmerge: bool,
    dry_run: bool,
) -> None:
    cmd = [
        sys.executable,
        "tools/dataset_converter/spd2kitti_detection/dair2kitti.py",
        "--source-root",
        str(source_root),
        "--target-root",
        str(target_root),
        "--split-path",
        str(split_path),
        "--label-type",
        label_type,
        "--sensor-view",
        sensor_view,
        "--temp-root",
        str(target_root / "_tmp_spd2kitti"),
    ]
    if no_classmerge:
        cmd.append("--no-classmerge")

    run(cmd, cwd=dair_root, dry_run=dry_run)

    # Preserve raw DAIR-side metadata/calibration/labels beside the KITTI folders.
    copy_file(source_root / "data_info.json", target_root / "data_info.json", dry_run)
    copy_tree(source_root / "calib", target_root / "calib", dry_run)
    copy_tree(source_root / "label", target_root / "label", dry_run)


def create_mmdet3d_infos(
    *,
    sparseocc_mmdet3d_root: Path,
    dataset_root: Path,
    dry_run: bool,
    skip: bool,
) -> None:
    if skip:
        print("[skip] mmdetection3d create_data.py")
        return

    cmd = [
        sys.executable,
        "tools/create_data.py",
        "kitti",
        "--root-path",
        str(dataset_root),
        "--out-dir",
        str(dataset_root),
        "--extra-tag",
        "kitti",
    ]
    env_pythonpath = str(sparseocc_mmdet3d_root)
    print(f"[env] PYTHONPATH={env_pythonpath}:$PYTHONPATH")
    if dry_run:
        print(f"[cmd] cd {sparseocc_mmdet3d_root} && {' '.join(cmd)}")
        return

    env = os.environ.copy()
    env["PYTHONPATH"] = env_pythonpath + os.pathsep + env.get("PYTHONPATH", "")
    subprocess.run(cmd, cwd=str(sparseocc_mmdet3d_root), env=env, check=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dair-root", type=Path, default=Path("/home/dun/DAIR-V2X"))
    parser.add_argument("--sparseocc-root", type=Path, default=Path("/home/dun/workspace/SparseOcc"))
    parser.add_argument(
        "--target-root",
        type=Path,
        default=Path("/home/dun/workspace/SparseOcc/mmdetection3d/data/DAIR-V2X-SPD"),
    )
    parser.add_argument(
        "--split-path",
        type=Path,
        default=Path("/home/dun/DAIR-V2X/data/split_datas/cooperative-split-data-spd.json"),
    )
    parser.add_argument("--label-type", choices=["lidar", "camera"], default="lidar")
    parser.add_argument("--classmerge", action="store_true", help="Merge vehicle classes like the DAIR default. Default keeps original classes.")
    parser.add_argument("--skip-mmdet3d-info", action="store_true", help="Only run DAIR SPD-to-KITTI conversion; do not create kitti_infos*.pkl.")
    parser.add_argument("--overwrite", action="store_true", help="Remove target-root before rebuilding.")
    parser.add_argument("--dry-run", action="store_true", help="Print actions without changing files.")
    args = parser.parse_args()

    dair_root = args.dair_root.resolve()
    sparseocc_root = args.sparseocc_root.resolve()
    sparseocc_mmdet3d_root = sparseocc_root / "mmdetection3d"
    target_root = args.target_root.resolve()
    source_dataset_root = dair_root / "data" / "DAIR-V2X-SPD"

    require(dair_root / "tools" / "dataset_converter" / "spd2kitti_detection" / "dair2kitti.py", "DAIR spd2kitti converter")
    require(source_dataset_root / "vehicle-side" / "data_info.json", "DAIR vehicle-side data_info.json")
    require(source_dataset_root / "infrastructure-side" / "data_info.json", "DAIR infrastructure-side data_info.json")
    require(args.split_path, "DAIR SPD split json")
    require(sparseocc_mmdet3d_root / "tools" / "create_data.py", "SparseOcc mmdetection3d create_data.py")

    if target_root.exists():
        if not args.overwrite:
            raise SystemExit(
                f"Target already exists: {target_root}\n"
                "Pass --overwrite to remove and rebuild it, or choose another --target-root."
            )
        print(f"[remove] {target_root}")
        if not args.dry_run:
            shutil.rmtree(target_root)

    if not args.dry_run:
        target_root.mkdir(parents=True, exist_ok=True)

    convert_side(
        dair_root=dair_root,
        source_root=source_dataset_root / "vehicle-side",
        target_root=target_root / "vehicle-side",
        split_path=args.split_path,
        sensor_view="vehicle",
        label_type=args.label_type,
        no_classmerge=not args.classmerge,
        dry_run=args.dry_run,
    )
    convert_side(
        dair_root=dair_root,
        source_root=source_dataset_root / "infrastructure-side",
        target_root=target_root / "infrastructure-side",
        split_path=args.split_path,
        sensor_view="infrastructure",
        label_type=args.label_type,
        no_classmerge=not args.classmerge,
        dry_run=args.dry_run,
    )

    copy_tree(source_dataset_root / "cooperative", target_root / "cooperative", args.dry_run)

    create_mmdet3d_infos(
        sparseocc_mmdet3d_root=sparseocc_mmdet3d_root,
        dataset_root=target_root / "vehicle-side",
        dry_run=args.dry_run,
        skip=args.skip_mmdet3d_info,
    )
    create_mmdet3d_infos(
        sparseocc_mmdet3d_root=sparseocc_mmdet3d_root,
        dataset_root=target_root / "infrastructure-side",
        dry_run=args.dry_run,
        skip=args.skip_mmdet3d_info,
    )

    print("[done] DAIR-V2X-SPD SparseOcc dataset rebuild completed.")


if __name__ == "__main__":
    main()
