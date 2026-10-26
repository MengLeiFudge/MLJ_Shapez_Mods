#!/usr/bin/env python3
"""七色双目标 MAM：从可观察目标反推至多三轮交换，输出可重放机器指令。

覆盖范围和完备性证明见同目录 README.md。不读取地图种子或生成记录。
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass
from functools import lru_cache
import json
import math
from pathlib import Path
import sys
import time
from typing import Iterator, Literal, Sequence

SLOTS = 12
FULL = (1 << SLOTS) - 1
RIGHT = (1 << 6) - 1
LEFT = FULL ^ RIGHT
JOINS = (1 << 0) | (1 << 6)
# 两位分别表示左切／右切；E→A/D→N 与游戏 trim 一致。
PIECES = "EADN"
COSTS = (6, 3, 3, 2)
COLORS = "urgybpcw"
DYES = (1, 2, 4)
Planes = tuple[int, int, int]
Operation = Literal["trimLeft", "trimRight", "seamCut", "seamErase", "rotate", "paint", "swap"]


def rotate_bits(bits: int, steps: int) -> int:
    """正数按顺时针移动角号；所有掩码限定为十二位。"""
    steps %= SLOTS
    return ((bits << steps) | (bits >> (SLOTS - steps))) & FULL


def rotate_pieces(pieces: tuple[int, ...], steps: int) -> tuple[int, ...]:
    return tuple(pieces[(i - steps) % SLOTS] for i in range(SLOTS))


def rotate_planes(planes: Planes, steps: int) -> Planes:
    return (rotate_bits(planes[0], steps), rotate_bits(planes[1], steps), rotate_bits(planes[2], steps))


def seam_choices(required: int, allowed: int) -> Iterator[int]:
    """枚举未知接缝；逆交换之后最多两位未知，故每路至多四项。"""
    unknown = allowed ^ required
    subset = unknown
    while True:
        yield required | subset
        if not subset:
            break
        subset = (subset - 1) & unknown


@lru_cache(maxsize=8192)
def coverage(pieces: tuple[int, ...], seams: int) -> int:
    """逐块从两端各用容量 8 渗入；重叠取并集，不跳过已染色角。"""
    covered = 0
    for start in range(SLOTS):
        if not seams & (1 << start):
            continue
        block = [start]
        for offset in range(1, SLOTS):
            index = (start + offset) % SLOTS
            if seams & (1 << index):
                break
            block.append(index)
        for path in (block, reversed(block)):
            remaining = 8
            for index in path:
                cost = COSTS[pieces[index]]
                if remaining < cost:
                    break
                remaining -= cost
                covered |= 1 << index
    return covered


@dataclass(frozen=True)
class Shape:
    """完整单层物料；三个位平面依次为红、绿、蓝。"""

    pieces: tuple[int, ...]
    seams: int
    colors: Planes

    @classmethod
    def parse(cls, key: str) -> Shape:
        if len(key) != 24:
            raise ValueError("目标必须是完整十二角的 24 字符短码")
        pieces: list[int] = []
        seams = 0
        planes = [0, 0, 0]
        for index in range(SLOTS):
            letter, color = key[2 * index : 2 * index + 2]
            if letter not in "EADNeadn" or color not in COLORS:
                raise ValueError(f"第 {index} 角无效：只支持 E/A/D/N 和七色 u/r/g/y/b/p/c/w")
            pieces.append(PIECES.index(letter.upper()))
            if letter.isupper():
                seams |= 1 << index
            value = COLORS.index(color)
            for channel in range(3):
                if value & (1 << channel):
                    planes[channel] |= 1 << index
        return cls(tuple(pieces), seams, (planes[0], planes[1], planes[2]))

    def key(self) -> str:
        result: list[str] = []
        for index, piece in enumerate(self.pieces):
            letter = PIECES[piece]
            value = sum((1 << channel) for channel in range(3) if self.colors[channel] & (1 << index))
            result.append((letter if self.seams & (1 << index) else letter.lower()) + COLORS[value])
        return "".join(result)

    def rotate(self, steps: int) -> Shape:
        return Shape(rotate_pieces(self.pieces, steps), rotate_bits(self.seams, steps), rotate_planes(self.colors, steps))

    def paint(self, dye: int) -> Shape:
        covered = coverage(self.pieces, self.seams)
        planes = [plane | covered if dye & (1 << channel) else plane for channel, plane in enumerate(self.colors)]
        return Shape(self.pieces, self.seams, (planes[0], planes[1], planes[2]))

    def seam(self, opened: bool) -> Shape:
        if bool(self.seams & 1) == opened:
            return self
        if opened:
            return Shape(self.pieces, self.seams | 1, self.colors)
        keep = FULL ^ ((1 << 0) | (1 << 11))
        return Shape(self.pieces, self.seams & ~1, (self.colors[0] & keep, self.colors[1] & keep, self.colors[2] & keep))

    def trim(self, left: bool) -> Shape:
        return Shape((self.pieces[0] | (1 if left else 2), *self.pieces[1:]), self.seams, self.colors)


RAW = Shape((0,) * SLOTS, 0, (0, 0, 0))


def splice_planes(right: Planes, left: Planes) -> Planes:
    return ((right[0] & RIGHT) | (left[0] & LEFT),
            (right[1] & RIGHT) | (left[1] & LEFT),
            (right[2] & RIGHT) | (left[2] & LEFT))


def swap(a: Shape, b: Shape) -> tuple[Shape, Shape]:
    """交换左六角，两个产物的 0／6 缝强制打开。"""
    def join(right: Shape, left: Shape) -> Shape:
        return Shape(right.pieces[:6] + left.pieces[6:],
                     (right.seams & RIGHT) | (left.seams & LEFT) | JOINS,
                     splice_planes(right.colors, left.colors))
    return join(a, b), join(b, a)


@dataclass(frozen=True)
class Constraint:
    """每一位 required⊆allowed；颜色的 must⊆may 表示所有可能前态。"""

    pieces: tuple[int, ...]
    required: int
    allowed: int
    must: Planes
    may: Planes

    @classmethod
    def exact(cls, shape: Shape) -> Constraint:
        return cls(shape.pieces, shape.seams, shape.seams, shape.colors, shape.colors)

    def rotate(self, steps: int) -> Constraint:
        return Constraint(rotate_pieces(self.pieces, steps), rotate_bits(self.required, steps),
                          rotate_bits(self.allowed, steps), rotate_planes(self.must, steps), rotate_planes(self.may, steps))

    def accepts_colors(self, colors: Planes) -> bool:
        return all(not (required & ~actual or actual & ~allowed)
                   for required, allowed, actual in zip(self.must, self.may, colors))


def undo_swap(a: Constraint, b: Constraint) -> tuple[Constraint, Constraint]:
    """已撤销后加工的两路交换回来；交换轴上的原缝状态保留为未知。"""
    def join(right: Constraint, left: Constraint) -> Constraint:
        seams = ((right.required & RIGHT) | (left.required & LEFT)) & ~JOINS
        return Constraint(right.pieces[:6] + left.pieces[6:], seams, seams | JOINS,
                          splice_planes(right.must, left.must), splice_planes(right.may, left.may))
    return join(a, b), join(b, a)


@dataclass(frozen=True)
class Preform:
    """一件灰圆的备料配方：切形、开初始缝、染色、加缝、染另一原色。"""

    pieces: tuple[int, ...]
    initial_seams: int
    added_seam: int
    first: int
    second: int

    def as_dict(self) -> dict[str, object]:
        return {"pieces": "".join(PIECES[piece] for piece in self.pieces),
                "initial_seams": [i for i in range(SLOTS) if self.initial_seams & (1 << i)],
                "first_dye": COLORS[self.first], "added_seam": self.added_seam, "second_dye": COLORS[self.second]}


@dataclass(frozen=True)
class Finish:
    """一次交换后，单路执行的消缝位置、顺时针旋转步数和染料。"""

    erased_seam: int
    rotation: int
    dye: int

    def as_dict(self) -> dict[str, object]:
        return {"erased_seam": self.erased_seam, "clockwise_steps": self.rotation, "dye": COLORS[self.dye]}


@dataclass(frozen=True)
class UndoOption:
    state: Constraint
    finish: Finish


@dataclass(frozen=True)
class Plan:
    preforms: tuple[Preform, Preform]
    rounds: tuple[tuple[Finish, Finish], ...] = ()


class SearchLimit(Exception):
    """资源预算耗尽；不表示目标无解。"""


class Solver:
    """按 0–3 轮逆推，缓存只省重复计算，不删去可能解。"""

    def __init__(self, seconds: float = 60, candidates: int = 200_000):
        if not math.isfinite(seconds) or seconds < 0 or candidates < 0:
            raise ValueError("seconds 和 candidates 必须为非负有限数；0 表示不限")
        self.seconds = seconds
        self.candidates = candidates
        self.started = time.monotonic()
        self.work = 0
        self.depth = 0
        self.find_preform = lru_cache(maxsize=16384)(self._find_preform)
        self.undo_options = lru_cache(maxsize=512)(self._undo_options)
        self.search = lru_cache(maxsize=8192)(self._search)

    def tick(self) -> None:
        self.work += 1
        if self.candidates and self.work > self.candidates:
            raise SearchLimit("候选预算耗尽，尚未求出；可增加 --candidates 或设为 0")
        if self.seconds and time.monotonic() - self.started >= self.seconds:
            raise SearchLimit("时间预算耗尽，尚未求出；可增加 --seconds 或设为 0")

    def statistics(self) -> dict[str, object]:
        return {"work_units": self.work, "seconds": round(time.monotonic() - self.started, 3),
                "current_depth": self.depth, "search_cache_hits": self.search.cache_info().hits,
                "preform_cache_hits": self.find_preform.cache_info().hits}

    def solve(self, a: Shape, b: Shape) -> Plan | None:
        self.started = time.monotonic()
        self.work = 0
        left, right = Constraint.exact(a), Constraint.exact(b)
        for depth in range(4):
            self.depth = depth
            plan = self.search(depth, left, right)
            if plan is not None:
                return plan
        return None

    def _find_preform(self, state: Constraint) -> Preform | None:
        for seams in seam_choices(state.required, state.allowed):
            if seams.bit_count() not in (4, 5):
                continue
            second_coverage = coverage(state.pieces, seams)
            for added in range(SLOTS):
                if not seams & (1 << added):
                    continue
                initial = seams & ~(1 << added)
                first_coverage = coverage(state.pieces, initial)
                for first in DYES:
                    for second in DYES:
                        if first == second:
                            continue
                        self.tick()
                        planes = tuple((first_coverage if first & (1 << channel) else 0)
                                       | (second_coverage if second & (1 << channel) else 0) for channel in range(3))
                        colors = (planes[0], planes[1], planes[2])
                        if state.accepts_colors(colors):
                            return Preform(state.pieces, initial, added, first, second)
        return None

    def _undo_options(self, state: Constraint) -> tuple[UndoOption, ...]:
        options: list[UndoOption] = []
        seen: set[Constraint] = set()
        for seams in seam_choices(state.required, state.allowed):
            covered = coverage(state.pieces, seams)
            for channel, dye in enumerate(DYES):
                self.tick()
                if covered & ~state.may[channel]:
                    continue
                lower = list(state.must)
                lower[channel] &= ~covered
                unpainted = Constraint(state.pieces, seams, seams, (lower[0], lower[1], lower[2]), state.may)
                for rotation in range(SLOTS):
                    unrotated = unpainted.rotate(-rotation)
                    for boundary in (0, 6):
                        self.tick()
                        bit = 1 << boundary
                        opposite = 1 << ((boundary + 6) % SLOTS)
                        adjacent = bit | (1 << ((boundary - 1) % SLOTS))
                        if unrotated.required & bit or not unrotated.required & opposite:
                            continue
                        if any(plane & adjacent for plane in unrotated.must):
                            continue
                        previous = Constraint(unrotated.pieces, unrotated.required | bit, unrotated.required | bit,
                                              unrotated.must, (unrotated.may[0] | adjacent, unrotated.may[1] | adjacent, unrotated.may[2] | adjacent))
                        if previous in seen:
                            continue
                        # 前态约束相同的动作任选其一：该前态内每个物料都能满足本层输出约束。
                        seen.add(previous)
                        options.append(UndoOption(previous, Finish(boundary, rotation, dye)))
        return tuple(options)

    def _search(self, depth: int, a: Constraint, b: Constraint) -> Plan | None:
        self.tick()
        minimum = a.required.bit_count() + b.required.bit_count()
        maximum = a.allowed.bit_count() + b.allowed.bit_count()
        if minimum > 10 + 2 * depth or maximum < 8 - 2 * depth:
            return None
        if depth == 0:
            first = self.find_preform(a)
            if first is None:
                return None
            second = self.find_preform(b)
            return Plan((first, second)) if second is not None else None
        first_options = self.undo_options(a)
        if not first_options:
            return None
        second_options = self.undo_options(b)
        for first in first_options:
            for second in second_options:
                self.tick()
                previous_a, previous_b = undo_swap(first.state, second.state)
                plan = self.search(depth - 1, previous_a, previous_b)
                if plan is not None:
                    return Plan(plan.preforms, (*plan.rounds, (first.finish, second.finish)))
        return None


def replay(plan: Plan, targets: tuple[Shape, Shape]) -> list[dict[str, object]]:
    """将配方展开为真实单机指令，从两件灰圆执行并记录每一步。"""
    shapes = [RAW, RAW]
    steps: list[dict[str, object]] = []

    def emit(operation: Operation, lane: int = 0, value: int = 0) -> None:
        command: dict[str, object] = {"step": len(steps) + 1, "operation": operation}
        if operation == "swap":
            shapes[:] = swap(shapes[0], shapes[1])
        else:
            command["lane"] = "AB"[lane]
            shape = shapes[lane]
            if operation == "rotate":
                if value % SLOTS == 0:
                    return
                command["clockwise_steps"] = value % SLOTS
                shape = shape.rotate(value)
            elif operation == "paint":
                command["dye"] = COLORS[value]
                shape = shape.paint(value)
            elif operation in ("seamCut", "seamErase"):
                shape = shape.seam(operation == "seamCut")
            elif operation in ("trimLeft", "trimRight"):
                shape = shape.trim(operation == "trimLeft")
            else:
                raise RuntimeError(f"未知机器操作：{operation}")
            shapes[lane] = shape
        command["after"] = [shape.key() for shape in shapes]
        steps.append(command)

    def at(operation: Operation, lane: int, index: int) -> None:
        emit("rotate", lane, -index)
        emit(operation, lane)
        emit("rotate", lane, index)

    for lane, preform in enumerate(plan.preforms):
        for index, piece in enumerate(preform.pieces):
            if not piece:
                continue
            emit("rotate", lane, -index)
            if piece & 1:
                emit("trimLeft", lane)
            if piece & 2:
                emit("trimRight", lane)
            emit("rotate", lane, index)
        for index in range(SLOTS):
            if preform.initial_seams & (1 << index):
                at("seamCut", lane, index)
        emit("paint", lane, preform.first)
        at("seamCut", lane, preform.added_seam)
        emit("paint", lane, preform.second)
    for finishes in plan.rounds:
        emit("swap")
        for lane, finish in enumerate(finishes):
            at("seamErase", lane, finish.erased_seam)
            emit("rotate", lane, finish.rotation)
            emit("paint", lane, finish.dye)
    if tuple(shapes) != targets:
        raise RuntimeError("求解结果正向重放未得到输入目标，未输出成功配方")
    return steps


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="七色双目标 MAM：不读取种子，反推最多三轮交换。")
    parser.add_argument("target_a", help="目标 A 的完整 24 字符短码")
    parser.add_argument("target_b", help="目标 B 的完整 24 字符短码")
    parser.add_argument("--seconds", type=float, default=60, help="求解秒数预算，默认 60；0 表示不限")
    parser.add_argument("--candidates", type=int, default=200_000, help="候选判断预算，默认 200000；0 表示不限")
    parser.add_argument("--output", type=Path, help="将 JSON 结果写入指定文件；省略时输出到终端")
    args = parser.parse_args(argv)
    result: dict[str, object]
    try:
        targets = (Shape.parse(args.target_a), Shape.parse(args.target_b))
        solver = Solver(args.seconds, args.candidates)
    except ValueError as error:
        result = {"status": "invalid_input", "message": str(error)}
        code = 4
    else:
        try:
            plan = solver.solve(*targets)
            if plan is None:
                result = {"status": "no_plan_in_template", "message": "已穷尽至三轮模板，不能据此断言其他加工路径不可达"}
                code = 3
            else:
                steps = replay(plan, targets)
                result = {"status": "solved", "targets": [shape.key() for shape in targets],
                          "preforms": [preform.as_dict() for preform in plan.preforms],
                          "rounds": [[finish.as_dict() for finish in finishes] for finishes in plan.rounds],
                          "swap_rounds": len(plan.rounds), "raw_shapes": 2, "dye_items": 4 + 2 * len(plan.rounds),
                          "machine_operations": len(steps), "steps": steps}
                code = 0
        except SearchLimit as error:
            result = {"status": "incomplete", "message": str(error)}
            code = 2
        except RuntimeError as error:
            result = {"status": "internal_error", "message": str(error)}
            code = 5
        result["statistics"] = solver.statistics()
    rendered = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
    if args.output:
        args.output.write_text(rendered, encoding="utf-8")
        print(f"{result['status']}: {args.output}", file=sys.stderr)
    else:
        sys.stdout.write(rendered)
    return code


if __name__ == "__main__":
    raise SystemExit(main())
