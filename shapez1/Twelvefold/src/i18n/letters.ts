/** 工坊来信按段落保存；正文仅使用粗体、行内代码及三个动态按键占位符。 */
export const lettersEnglish = {
    "letter.archive": "Workshop letters",
    "letter.supply.title": "The old workshop keeper's first letter · Mining and transport",
    "letter.supply.body": `Dear new workshop keeper,
By the time you open this letter, you must be standing at the gates of **Twelvefold**! The old place has been gathering dust for quite a while, but the mineral veins below are still full of life. From today on, the workshop is yours to run!
You may have noticed that our raw material is rather different: a smooth, round **circle of ore**, with **no ready-made dividing lines** on its surface.
Let's start with a little warm-up. I've left your supplies in bottom slots **1 (belts), 4 (chainable miners), and 0 (trash)**, as well as the shared toolbar above. Our miners can **connect head to tail, passing the whole vein's output along one chain**.
A few workshop shortcuts: while holding a building, press **<cycleKey>** to cycle through its group's variants, or **<flipHKey> / <flipVKey>** to flip it horizontally or vertically. We only have **red, green, and blue primary dyes**; other colors come from overdyeing. The mod also supports **Sandbox Mode+** and **BPStrings** blueprints.
You can reread my letters anytime. Look for **Workshop letters** above the orders on the left.
Set those miners on the ore and send your first batch into the hub. Let's get the old workshop running again. Have fun!
— MengLei, keeping watch from afar`,
    "letter.seams.title": "Workshop letter · Milestone 2: Seams and rotation",
    "letter.seams.body": `Dear workshop keeper,
I can hear the hub rumbling! Congratulations on your first ore delivery. The old workshop is waking up again, and I've given the generators a boost: **all buildings now run at 3x**!
Selling raw ore is only the beginning. You'll find a **seam cutter in slot 7** and **±120° rotators in slot 6**.
A whole circle cannot be painted or divided directly. First, use the **seam cutter to open a seam at the very top**, then **rotate the shape to other angles** and cut more seams. Press **<cycleKey>** or **<flipHKey> / <flipVKey>** to switch rotation direction. **These seams are the entrances for the work ahead!**
Try giving that round ore a few evenly spaced seams. Can you divide it into three neat sections?
— MengLei`,
    "letter.dye.title": "Workshop letter · Milestone 3: Dyeing and overdyeing",
    "letter.dye.body": `Dear workshop keeper,
You're getting quite good at seams and rotation, so it's time to hand you the keys to the paint room. **Building speed is now 4x!** Look in **slot 9 for the painter**, and **slot 2 for the balancer, three-to-one merger, and one-to-three splitter**. **Slot 3** now also has a **smart tunnel that automatically detects side ports**.
Our **painter** has a particular habit: **dye enters through open seams and seeps out to both sides**. With no seam, there's nowhere for the dye to enter!
But the ore fields only supply **red, green, and blue**, while the new order asks for cyan and white. The secret is **overdyeing**: **send an already painted shape through another primary dye, and the colors mix directly inside the shape**. Go and try a little color magic!
— MengLei`,
    "letter.corners.title": "Workshop letter · Milestone 4: Corner cutting",
    "letter.corners.body": `Dear workshop keeper,
Those colorful products have brightened the whole workshop! Your reward is **5x building speed**, and the stars of today's delivery: **left and right corner cutters in slot 5**.
A shape **does not need a seam** for corner cutting. Both machines work on **the same corner just right of the top**, trimming **its left or right curved side into a straight slope**. Trim **both sides of that same corner**, and it becomes a sharp little point. Press **<cycleKey>** or **<flipHKey> / <flipVKey>** while holding a cutter to switch sides.
You'll also find **±60° rotators in slot 6**, a **crossing in slot 1**, and **a Tier II smart tunnel with a longer range in slot 3**. After the first target in this milestone, I'll send you an even finer rotation angle. Give the new tools a try!
— MengLei`,
    "letter.penetrate.title": "Workshop letter · Milestone 5: Seepage range",
    "letter.penetrate.body": `Dear workshop keeper,
Your corner cutting is looking sharp! Completing the previous milestone's two orders has supplied **both ±30° and ±90° rotators**, and **building speed is now 6x**. As you finish the next orders, **slot 6 will also gain the remaining 180° and ±150° rotators**. Wait a moment: if you can turn by 30°, how many sections can that full circle have?
There are no complicated new processing machines here, but there's a question at the heart of the workshop: **why does dye sometimes reach only the two neighboring corners, yet sometimes seep across many more?**
Here's a small hint: **large round corners, trimmed slopes, and tiny pointed corners consume different amounts of dye**. Will you cut before painting, or **leave a large round corner as a barrier, then trim it after painting**? Experiment and get to know the dye's habits!
— MengLei`,
    "letter.erase.title": "Workshop letter · Milestone 6: Seam erasing",
    "letter.erase.body": `Dear workshop keeper,
You've mastered some tricky barriers and cutting orders! With that last delivery, I've added the remarkable **seam eraser to slot 7**, opened the **hyperlink network in slot 8**, and brought the workshop up to **8x building speed**!
Perhaps you've had to open a seam to get dye into a corner, only to find that the finished product shouldn't have that seam at all—and the neighbors have picked up some unwanted color too.
The **seam eraser** can **close the seam at the very top and wipe all color from the two corners directly beside it**. How you use temporary dye entrances and erase their traces is up to you!
— MengLei`,
    "letter.trial.title": "Workshop letter · Milestone 7: Final trial",
    "letter.trial.body": `Dear workshop keeper,
A round of applause! Seams, seep painting, corner cutting, and seam erasing: you've learned all four workshop crafts. The old place looks better than ever. Now comes the final step toward a fully automatic workshop—the **final trial**!
On the regular layer, **slots 5 and 7** now hold the **template cutter and template seam eraser**. The **wires layer** is also open, with **both wires, crossing/straight/corner wires, switches, and constant signals**. Feed a shape signal into the **material-inlet side** as a template: it can **apply cuts and seams around the whole shape in one machine, or erase multiple marked seams and clear their neighboring colors at once**!
I've left the basic gates, comparators, displays, virtual rotators and signal receivers in your toolbox. Deliver one trial order, then click **Circuit lab** above the orders on the left. You can work on several challenges in parallel.
Connect the inputs at the bottom to **Y** at the top and press **Start check**. A green light means you passed. If your answer differs, the lab holds that input so you can trace the mistake. You can use basic gates or reuse the tools you've earned. Where both versions are available, either one earns the same tools.
**Finish all six orders and pass all eight challenges** to unlock freeplay. Your circuits stay in the lab when you return to the factory.
— MengLei`,
    "letter.freeplay.title": "A graduation letter from MengLei · Freeplay is open!",
    "letter.freeplay.body": `Dear master workshop keeper,
Confetti! Congratulations on completing the final trial and collecting every machine and circuit component in **Twelvefold**. You've brought this abandoned workshop back to life!
The stage is yours: **freeplay is now open!** The **Signal receiver (No erasure) (\`R\`) and Signal receiver (With erasure) (\`RⅡ\`)** by the hub offer two independent, never-ending order routes.
One tests your barriers and staged cutting with **no erasure**; the other invites temporary dye entrances and cleanup **with erasure**. Both begin with simple, single-color orders, bringing new challenges every 10 levels.
Here's a promise for both routes, even when you erase seams. **Each primary dye you need can do its job in a single pass.** Count how many corners need each primary, including the ones in mixed colors. Try the smallest group first and work your way up. Ties can go in either order.
When you borrow a corner for dyeing, check both sides of the seam before you erase it. Have you put any color there that you want to keep?
Finish either route's order without building or dismantling anything during that order, and the whole workshop speeds up from **8x to 24x**. Building or dismantling returns it to **8x**. Your delivery counts stay as they are.
Gather your circuit tools and build your own **Make Anything Machine (MAM)**, ready to analyze and manufacture the shapes ahead. Whatever the next order brings, may your workshop keep running forever!
— MengLei, always proud of you`,
} as const;
export const lettersChinese: Record<keyof typeof lettersEnglish, string> = {
    "letter.archive": "工坊来信",
    "letter.supply.title": "来自老工坊主的第一封信 · 开采与运输",
    "letter.supply.body": `亲爱的新任工坊主：
当你拆开这封信的时候，你应该已经站在**「萌泪的不妙工坊」**的大门前了吧？这间老工坊荒废好久啦，到处都是灰尘，但地底下的矿脉依然充满活力！从今天起，这里就正式交给你打理喽～
你大概已经发现了，我们这儿出产的原料和别处完全不一样——它们是圆滚滚、软乎乎的**整圆原矿**，表面光滑得**没有任何现成的分界线**。
万事开头难，咱们先从最简单的热身开始！我在底栏的 **1 号位（传送带）、4 号位（链式开采器）、0 号位（垃圾桶）** 以及上方的共用工具栏里，给你备齐了开荒家当。这里的开采器可以**首尾相接串联在一起，把整片矿脉一路汇总送出**。
顺便教你几个在工坊里干活的小窍门：手里拿着建筑时，按 **<cycleKey> 键**可以在同组工具里来回切换变体；按 **<flipHKey> / <flipVKey> 键**可以水平或垂直翻转机器。工坊里**只有红、绿、蓝三种原色颜料**，想要别的颜色全靠后续叠色；模组也已经贴心兼容好 **沙盒模式+** 和 **BPStrings** 蓝图啦。
想翻翻我以前写的信，就点左边订单上方的**工坊来信**，我都给你收好啦！
快去把开采器架到矿脉上，把第一批原矿呼噜呼噜送进中心交付台，让老工坊重新转起来吧！祝你玩得开心～
—— 留守远方的萌泪`,
    "letter.seams.title": "工坊来信 · 里程碑 2：开缝与旋转",
    "letter.seams.body": `亲爱的工坊主：
哇，听到中心交付台传来的轰鸣声了！恭喜你顺利完成了第一批原矿交付，沉睡的老工坊终于恢复生机啦！我也顺手帮你给全厂的发电机加了把劲，**所有建筑的运转速度都提升到 3x** 喽！
光卖原矿可算不上真正的工坊，今天我在你的快捷栏 **7 号位**放了**开缝机**，在 **6 号位**放了**旋转器（±120°）**。
在这座工坊里，完整的圆是没法直接上色或拆分的。你得先用**开缝机在图形正上方切开一道缝隙**，再配合**旋转器把图形转到不同角度**继续切缝（按 **<cycleKey> 键**或 **<flipHKey> / <flipVKey> 键**都可以切换正反旋转方向哦）。**这些切开的缝隙，就是后续一切加工的入口！**
先试着给圆滚滚的原矿切出几道均匀的缝隙，看看能不能把它分成整齐的三瓣吧！
—— 萌泪`,
    "letter.dye.title": "工坊来信 · 里程碑 3：染色与复染",
    "letter.dye.body": `亲爱的工坊主：
咔嚓咔嚓，看你把开缝和旋转玩得这么溜，我就可以放心把颜料房的钥匙交给你啦！恭喜你迈入新的阶段，全厂**建筑速度已经提升到 4x**！快看看你的快捷栏：**9 号位**新添了**染色机**，**2 号位**也放好了理线必备的**平衡器、三合一合并器与一分三分流器**，**3 号位**还开放了能**自动识别侧面接口的智能隧道**。
我们工坊的**染色机**脾气很特别：**颜料只能从被切开的缝隙处流进去，顺着缝隙向两边渗透染色**；要是图形上连一道缝都没有，颜料可是流不进去的！
另外你一定在好奇：矿地上只有**红、绿、蓝**三种原色，可新订单却要青色和白色，这可怎么办？秘密就在于**复染**——**把已经染过色的图形再送进染色机染上另一种原色，两种颜料就会在图形里直接叠加混合出新颜色**！快去试试这道神奇的色彩魔法吧～
—— 萌泪`,
    "letter.corners.title": "工坊来信 · 里程碑 4：切削",
    "letter.corners.body": `亲爱的工坊主：
太漂亮了！五颜六色的成品一出来，整个工坊都亮堂了起来！为了犒劳能干的你，全厂**建筑速度提升到了 5x**，而且今天要为你揭晓工坊的重头戏——我已经把**左切角机与右切角机**放进了快捷栏的 **5 号位**！
不管图形有没有切过缝，只要送进切角机，这两台机器都会对准**正上方偏右的那同一个角**动刀：**分别削去它左侧或右侧鼓鼓的弧面，修出利落的斜边**；如果对这同一个角**左右两边各削一次，它就会变成最尖的小尖角**（拿着切角机按 **<cycleKey> 键**或 **<flipHKey> / <flipVKey> 键**都能切换左右斜边）。
与此同时，**6 号位**新增了 **±60° 旋转器**，**1 号位**补上了**交叉器**，**3 号位**则追加了**跨距更远的二级智能隧道**。而且在这一阶段完成首个目标后，我还会给你补上更精细的旋转角度。快用新工具试试看吧！
—— 萌泪`,
    "letter.penetrate.title": "工坊来信 · 里程碑 5：渗透范围",
    "letter.penetrate.body": `亲爱的工坊主：
看你切角切得又快又准，老工坊以前的招牌产品终于可以重出江湖啦！刚才做完上一阶段的两份订单，**±30° 与 ±90° 旋转器**已经全部就位，全厂**建筑速度也正式升上了 6x**；而在接下来的生产里，随着你一步步完成订单，**6 号位**里最后的 **180° 和 ±150° 旋转器**也会陆续配齐！等等，既然连 30° 都能转了，那这一整圈到底能切出多少块呢？
这一关没有复杂的加工新机器，但藏着工坊最核心的一道谜题：**为什么有时候颜料顺着一道缝只能染到旁边两格，有时候却能一路蔓延染好几格？**
悄悄提示你一下：**圆鼓鼓的大圆角，和被削小后的斜角、小尖角，消耗的颜料可不一样多哦！** 是先切角再染色，还是**先留着大圆角当挡板拦住颜料、染完色再去切角**？开动你的小脑筋试一试，摸清颜料渗透的脾气吧！
—— 萌泪`,
    "letter.erase.title": "工坊来信 · 里程碑 6：消缝",
    "letter.erase.body": `亲爱的工坊主：
真不愧是你！连那么刁钻的挡色和切削顺序都被你拿下了！在刚才的最后一单里，我已经把工坊最神奇的黑科技**消缝机**放进了快捷栏 **7 号位**，还在 **8 号位**开放了远距离传物神器**超链接网络**，全厂**建筑速度也升到了 8x**！
你之前一定遇到过这种烦恼吧：为了把颜料送进某个角落，不得不先切开一道缝，可最终成品偏偏不想要这道缝，甚至缝旁边的格子还被顺带染脏了……
现在有了**消缝机**，一切都迎刃而解啦！它可以**把正上方的那道缝隙重新合拢消除，并且同时把这道缝左右相邻两格的颜色擦得干干净净**！至于怎么借道染色再擦掉痕迹，就交给你大显身手喽！
—— 萌泪`,
    "letter.trial.title": "工坊来信 · 里程碑 7：最终试炼",
    "letter.trial.body": `亲爱的工坊主：
为你鼓掌！开缝、渗染、切角、消缝四大手艺你已经全部出师，现在的老工坊比当年最辉煌的时候还要气派！接下来，就是通往全自动工坊的最后一道大考——**最终试炼**！
这次我在实体层 **5 号位**和 **7 号位**分别给你添置了**电路切割机**和**电路消缝机**，并且正式为你打开了**电路层**（含**两种导线、交叉电线、直通电线、转角电线、开关与恒定信号**）。只要从新机器的**进料侧接入图形模板信号**，它们就能**在一台机器里同时按模板完成整圈的切角与开缝，或者一次性消掉模板指定的多条缝并清空邻格颜色**！
基础逻辑门、相等比较器、三极管、过滤器、显示器、虚拟旋转机和信号接收器都备好啦！交完第一张订单，就去左边订单上方的**电路试验场**看看。一次有好几道题可选，先做哪道都行。
把下方的输入接到上方的 **Y**，点**开始验收**。亮绿灯就过关啦！要是算错了，输入会停在出错的那一组，你可以顺着线路找原因。用基础门慢慢搭，或者复用已经拿到的器件都行。同一题有两种做法时，任选一种通过就能拿到奖励。
试验场会替你保留每道题的电路，点**返回工厂**就能回来接着生产。**交齐六张试炼订单、通过八道电路挑战**，自由模式就开门啦！
—— 萌泪`,
    "letter.freeplay.title": "来自萌泪的毕业贺信 · 自由模式开启！",
    "letter.freeplay.body": `亲爱的大工坊主：
撒花撒花！恭喜你完成了最终试炼的全部考验，集齐了「萌泪的不妙工坊」的所有机器与电路元件，这座曾经荒废的工坊已经在你手里彻底复活啦！
从现在开始，**自由模式**的大舞台正式向你敞开！中心交付台旁边的**信号接收器（无消色）（\`R\`）与信号接收器（有消色）（\`RⅡ\`）**会同时为你提供两条独立的源源不断的订单路线：
一条是考验极致挡色与分步切削的**「无消色」路线**，另一条是大刀阔斧借道清色的**「有消色」路线**。两条路线都会从最简单的单色订单起步，每 10 关一步步给你提出更有意思的新挑战。
悄悄告诉你一个两条路线都管用的诀窍，哪怕中途要消色，**每种用得上的原色，染一轮就够了**。数数成品里各有多少个角需要红、绿、蓝，别漏了混在别的颜色里的那一份。试着**从少到多**安排染料，数量相同就随你挑啦！
要借别的角给染料让路，消缝前记得看看两边。那儿有没有已经染好、舍不得擦掉的颜色？
在任一路线完成一单，且这单期间全程没有建造或拆除，全厂速度就会从 **8x 升到 24x**。再次建造或拆除会回到 **8x**，订单要求和已交数量照常。
叫上你解锁的全部电路神器，去搭建那台属于你的、能自动拆解并制造一切图形的**终极全自动机器（MAM）**吧！无论未来订单怎么变，你的不妙工坊都会永不停歇地运转下去～
—— 永远为你骄傲的萌泪`,
};
