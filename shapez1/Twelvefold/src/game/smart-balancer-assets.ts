import mergeCenter from "../../assets/industries/merge-center.png";
import mergeLeft from "../../assets/industries/merge-left.png";
import mergeRight from "../../assets/industries/merge-right.png";
import mergeBoth from "../../assets/industries/merge-both.png";
import mergeCenterBlueprint from "../../assets/industries/merge-center-blueprint.png";
import mergeLeftBlueprint from "../../assets/industries/merge-left-blueprint.png";
import mergeRightBlueprint from "../../assets/industries/merge-right-blueprint.png";
import mergeBothBlueprint from "../../assets/industries/merge-both-blueprint.png";
import splitCenter from "../../assets/industries/split-center.png";
import splitLeft from "../../assets/industries/split-left.png";
import splitRight from "../../assets/industries/split-right.png";
import splitBoth from "../../assets/industries/split-both.png";
import splitCenterBlueprint from "../../assets/industries/split-center-blueprint.png";
import splitLeftBlueprint from "../../assets/industries/split-left-blueprint.png";
import splitRightBlueprint from "../../assets/industries/split-right-blueprint.png";
import splitBothBlueprint from "../../assets/industries/split-both-blueprint.png";
import { BORROWED } from "./borrowed-assets.ts";

// SI 的五种连接外观：直连、左支、右支、三支、两侧支。
export const SMART_BALANCER_SPRITES = {
    merge: [mergeCenter, mergeLeft, mergeRight, BORROWED.merge!.building, mergeBoth],
    split: [splitCenter, splitLeft, splitRight, BORROWED.split!.building, splitBoth],
};
export const SMART_BALANCER_BLUEPRINTS = {
    merge: [mergeCenterBlueprint, mergeLeftBlueprint, mergeRightBlueprint, BORROWED.merge!.blueprint!, mergeBothBlueprint],
    split: [splitCenterBlueprint, splitLeftBlueprint, splitRightBlueprint, BORROWED.split!.blueprint!, splitBothBlueprint],
};
