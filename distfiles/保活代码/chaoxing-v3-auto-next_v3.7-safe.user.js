// ==UserScript==
// @name         学习通自动播放 + 自动下一节（基于原 V3 脚本）
// @namespace    local.xuexitong.playerV3
// @version      3.7.0-safe
// @description  原 V3 全部功能（自动播放、保活恢复、步骤切换、章节测验跳过、目录切换）+ 自动下一节 + 安全模式补丁：默认不再点「下一节」按钮（该按钮会走到章节测验任务点），有目录节点才跳，出现测验页自动退回；见文件末尾 v3.7 补丁说明
//
// ---- 关于域名匹配（"我这台能用、别的电脑用不了"的常见原因）----
// 原来只匹配 4 个固定域名 + 固定路径 /mooc-ans/mycourse/studentstudy。
// 换学校/换课程/换入口时，实际域名可能是 mooc1-3、mooc1-4…，或路径里没有 /mooc-ans/，
// 那样脚本**根本不会被注入**。这里改成通配。
// 说明：以 // 开头的行在元数据块里只是注释，不会影响解析。
//
// @match        *://*.chaoxing.com/mooc-ans/mycourse/studentstudy*
// @match        *://*.chaoxing.com/mycourse/studentstudy*
// @match        *://*.chaoxing.com/mooc-ans/mycourse/studentstudyspace*
// @match        *://*.chaoxing.com/mycourse/studentstudyspace*
// @grant        none
// @run-at       document-idle
// ==/UserScript==

/*
 * ============================================================================
 *  本文件 = 你原来的 V3 脚本 + 一个新功能
 * ============================================================================
 *  【新增】自动下一节：视频播完后，优先点击页面上**可见的**「下一节」按钮。
 *
 *  为什么用按钮而不是原来的目录点击：
 *    「下一节」按钮是"从页面当前小节前进一节"，等价于学生点一下，
 *    脚本**不需要知道自己在第几节**，因此不依赖目录节点的 class / 层级结构。
 *
 *  按钮候选来自实测（你 2026-10-14 的页面诊断）：
 *      可见： div#right2.orientationright      （onclick="PCount.next(...)"）
 *      隐藏： div#right1 / a.nextChapter / a.jb_btn / ...（都用 :visible 过滤掉）
 *  找不到可见按钮时，自动退回原脚本的 nextUnit()（点目录节点），行为不变。
 *
 *  点击后会核对"页面是否真的前进了"（视频地址/时长/播放位置/步骤标题/正文长度），
 *  连续 maxNextFailures 次没变化就判定已到末尾并停止，不会无限空点。
 *
 *  【保留】原脚本全部功能，一个没删：
 *    自动播放、暂停/卡住保活恢复、静音兜底、视频事件绑定、视频页签切换、
 *    章节测验跳过、目录树解析与 playCurrentIndex/nextUnit、页面级守卫、destroy。
 *
 *  【边界】按你第一条要求：不倍速（默认 1.0x）、不伪造数据。
 *    想恢复原脚本的 1.5x，只改下面 configs.playbackRate 这一行。
 * ============================================================================
 */
(function () {
    const APP_KEY = '__xuexitongPlayerV3';
    const BOOT_TIMER_KEY = '__xuexitongPlayerV3BootTimer';
    const BADGE_ID = '__xuexitong_badge';
    const SCRIPT_VERSION = '3.6.0';

    /*
     * ===== jQuery 多来源兜底 =====
     * 原脚本只用 code.jquery.com。国内网络 / 学校网 / 公司网经常连不上它，
     * 连不上时脚本只打印一行红字就**完全不启动**——换台电脑就"用不了"，这是最常见的原因。
     * 现在：先用页面自带的 jQuery，没有再按顺序试多个 CDN，每一个都有 7 秒超时。
     */
    const JQUERY_SOURCES = [
        'https://cdn.jsdelivr.net/npm/jquery@3.6.0/dist/jquery.min.js',
        'https://unpkg.com/jquery@3.6.0/dist/jquery.min.js',
        'https://lib.baomitu.com/jquery/3.6.0/jquery.min.js',
        'https://cdn.bootcdn.net/ajax/libs/jquery/3.6.0/jquery.min.js',
        'https://code.jquery.com/jquery-3.6.0.min.js'
    ];

    const getJQ = function () {
        return (window.jQuery && window.jQuery.fn) ? window.jQuery : null;
    };

    /* ===== 状态角标：一眼看出"到底跑没跑起来"（排查跨电脑问题靠它）===== */
    let lastErrorText = '';

    function setBadge(text, color) {
        try {
            if (!document.body) return;
            let el = document.getElementById(BADGE_ID);
            if (!el) {
                el = document.createElement('div');
                el.id = BADGE_ID;
                el.title = '点击复制环境信息（排查问题时把它发我）';
                el.addEventListener('click', function () {
                    const info = envInfo() + (lastErrorText ? '\n\n最近错误: ' + lastErrorText : '');
                    try {
                        if (navigator.clipboard && navigator.clipboard.writeText) {
                            navigator.clipboard.writeText(info).then(function () {
                                el.textContent = '已复制，粘贴发给对方即可';
                            }).catch(function () { console.log(info); });
                        } else {
                            console.log(info);
                            el.textContent = '已打印到控制台';
                        }
                    } catch (e) {
                        console.log(info);
                    }
                });
                document.body.appendChild(el);
            }
            el.textContent = text;
            el.style.cssText = [
                'position:fixed', 'left:8px', 'bottom:8px', 'z-index:2147483000',
                'padding:4px 9px', 'border-radius:5px', 'color:#fff',
                'background:' + color, 'opacity:.9', 'cursor:pointer',
                'font:12px/1.5 system-ui,-apple-system,"Microsoft YaHei",sans-serif',
                'box-shadow:0 2px 6px rgba(0,0,0,.25)', 'user-select:none'
            ].join(';');
        } catch (e) { /* 角标只是辅助，失败不影响主流程 */ }
    }

    // 环境自述：只报告事实，便于远程判断是"没注入 / 没 jQuery / 不是顶层窗口 / 没有目录"
    function envInfo() {
        const jq = getJQ();
        let manager = '未知';
        try {
            if (typeof GM_info !== 'undefined' && GM_info) {
                manager = (GM_info.scriptHandler || '?') + ' ' + (GM_info.version || '');
            }
        } catch (e) { /* ignore */ }
        let treeInFrame = false;
        try {
            treeInFrame = !document.getElementById('coursetree') &&
                Array.prototype.some.call(document.querySelectorAll('iframe'), function (f) {
                    try { return !!(f.contentDocument && f.contentDocument.getElementById('coursetree')); }
                    catch (e) { return false; }
                });
        } catch (e) { /* ignore */ }
        return [
            '学习通脚本 v' + SCRIPT_VERSION,
            '当前地址: ' + location.href,
            '是否顶层窗口: ' + (window.top === window.self ? '是' : '否（在 iframe 里）'),
            'jQuery: ' + (jq ? jq.fn.jquery : '无'),
            '用户脚本管理器: ' + manager,
            '#coursetree 在顶层文档: ' + (document.getElementById('coursetree') ? '有' : '无'),
            '#coursetree 在子框架里: ' + (treeInFrame ? '是（当前版本只支持顶层文档）' : '否'),
            '页面 iframe 数量: ' + document.querySelectorAll('iframe').length,
            '时间: ' + new Date().toLocaleString()
        ].join('\n');
    }

    // 旧的实例先清掉（保持原逻辑）
    const previousApp = window[APP_KEY];
    if (previousApp && typeof previousApp.destroy === 'function') {
        previousApp.destroy();
    }
    if (window[BOOT_TIMER_KEY]) {
        clearInterval(window[BOOT_TIMER_KEY]);
        window[BOOT_TIMER_KEY] = null;
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', boot);
    } else {
        boot();
    }

    function boot() {
        setBadge('学习通脚本 v' + SCRIPT_VERSION + ' 正在启动…', '#607D8B');
        ensureJQuery().then(function (info) {
            console.log('%c[学习通] v' + SCRIPT_VERSION + ' 已启动，jQuery ' + info.version +
                '（来源：' + (info.source === 'page' ? '页面自带' : info.source) + '）',
                'color:#4CAF50;font-weight:bold');
            console.log(envInfo());
            setBadge('学习通脚本 v' + SCRIPT_VERSION + ' · 运行中', '#2E7D32');
            waitForCoursePage();
        }).catch(function (err) {
            lastErrorText = String(err && err.message || err);
            console.error('%c[学习通] jQuery 加载失败：' + lastErrorText +
                '\n脚本未启动。请检查是否被网络/广告拦截插件拦住；也可把本文件顶部的 JQUERY_SOURCES 换成能访问的地址。',
                'color:#F44336;font-weight:bold');
            console.error(envInfo());
            setBadge('学习通脚本：jQuery 加载失败（点我复制详情）', '#F44336');
        });
    }

    function ensureJQuery() {
        return new Promise(function (resolve, reject) {
            const jq0 = getJQ();
            if (jq0) return resolve({ source: 'page', version: jq0.fn.jquery });

            let i = 0;
            const tryNext = function () {
                if (i >= JQUERY_SOURCES.length) {
                    return reject(new Error('所有 jQuery 来源都加载失败（共 ' + JQUERY_SOURCES.length + ' 个）'));
                }
                const src = JQUERY_SOURCES[i++];
                const el = document.createElement('script');
                el.src = src;
                el.async = true;
                let settled = false;
                const finish = function (ok, why) {
                    if (settled) return;
                    settled = true;
                    clearTimeout(timer);
                    if (ok) {
                        const jq = getJQ();
                        if (jq) resolve({ source: src, version: jq.fn.jquery });
                        else { el.remove(); tryNext(); }
                    } else {
                        console.warn('%c[学习通] jQuery 来源失败：' + src + '（' + why + '），换下一个', 'color:#FF9800');
                        el.remove();
                        tryNext();
                    }
                };
                const timer = setTimeout(function () { finish(false, '7 秒超时'); }, 7000);
                el.onload = function () { finish(true); };
                el.onerror = function () { finish(false, '加载错误或被拦截'); };
                (document.head || document.documentElement).appendChild(el);
            };
            tryNext();
        });
    }

    function waitForCoursePage() {
        let attempts = 0;
        const maxAttempts = 20;
        window[BOOT_TIMER_KEY] = setInterval(() => {
            if ($('#coursetree').length > 0) {
                clearInterval(window[BOOT_TIMER_KEY]);
                window[BOOT_TIMER_KEY] = null;
                initializePlayer();
                return;
            }
            attempts++;
            if (attempts >= maxAttempts) {
                clearInterval(window[BOOT_TIMER_KEY]);
                window[BOOT_TIMER_KEY] = null;
                // 原脚本在这里直接放弃。这里加一个退路：只要页面上已经有播放器，
                // 仍旧启动（有些课程页没有 #coursetree 这个 id），否则才报错。
                const hasVideo = $('iframe').toArray().some(function (f) {
                    try {
                        const d = f.contentDocument;
                        return !!(d && d.querySelector('video'));
                    } catch (e) { return false; }
                });
                if (hasVideo) {
                    console.warn('%c[学习通] 未检测到 #coursetree，但已发现播放器，仍启动脚本（自动下一节走按钮路径）。',
                        'color:#FF9800;font-weight:bold');
                    initializePlayer();
                    return;
                }
                console.error('%c脚本启动超时：未检测到课程目录（#coursetree）也未发现播放器。请确认当前处于课程播放页。',
                    'color:#F44336;font-weight:bold');
            }
        }, 1000);
    }

    function initializePlayer() {
        const app = {
            configs: {
                // ↓↓↓ 你第一条要求是"禁止倍速"，所以这里默认 1.0。想恢复原脚本的 1.5 就把 1 改成 1.5
                playbackRate: 1.0,
                autoplay: true,
                retryInterval: 2000,
                maxRetries: 10,
                videoCheckInterval: 1000,
                guardNoProgressMs: 7000,
                guardResumeCooldownMs: 1500,
                // 文档/图文步骤（无视频）：学习通的课程里很常见（截图里 15.2 的"知识学习"就是）。
                // 默认为 true —— 否则脚本会停在第一个文档步骤不动。
                // 注意：文档步骤只是"跳过"，脚本不会替你去点它的任务点；若该文档必须手动完成，
                // 请把它设为 false，脚本会停在那里提示你。
                autoAdvanceNoVideo: true,
                noVideoGraceMs: 8000,             // 无视频步骤等多久再推进（给页面加载/自动标记留时间）
                videoStepRetryMs: 20000,          // 步骤是"视频"但播放器一直没出现时，多久重试一次加载

                // ===== 新增：自动下一节 =====
                autoNextSection: true,            // 视频播完后自动进入下一节
                preferSidebarNode: true,          // 优先点右侧目录里的"下一节"节点（直接进下一节视频）
                skipChapterTest: true,            // 遇到章节测验步骤时：不进入测验，直接跳到下一节
                nextSwitchWaitMs: 5000,           // 点完之后等多久判断"页面是否真的前进了"（页面加载慢，别太短）
                maxNextFailures: 3,               // 连续几次"点了没反应"才判定课程已学完（避免网络慢误判）
                minAdvanceIntervalMs: 5000,       // 两次跳转的最小间隔（防旧 ended 事件触发第二次跳转，导致跳回/跳错）
                newVideoTimeoutMs: 15000,         // 跳转后最多等多久新视频（超时就不再等，避免永久卡住）
                sidebarIndexRemember: true,       // 记住"点过第几个教学点"，比高亮识别更可靠
                maxSidebarSkips: 5,               // 连续判定"不是可跳转节点"时最多跳过几个（防止一路跳过整门课）
                watchdogIntervalMs: 6000,         // 看门狗检查周期（兜住所有"卡住不动"）
                // 候选按钮，按优先级排列；只用**可见**的（jQuery :visible）
                nextButtonSelectors: [
                    '#right2',                    // ← 实测：可见的那个
                    '[onclick*="PCount.next"]',   // ← 按行为特征匹配，页面改 id 也能命中
                    '[onclick*="next"]',
                    '.orientationright',
                    '#right1',
                    '.nextChapter',
                    '.nextbutton',
                    '#prevNextFocusNext',
                    '.prev_next'
                ],
                // 视频播完后延迟多久再点（等页面把"已完成"写回）
                nextSectionDelayMs: 1000
            },
            _videoEl: null,
            _treeContainerEl: null,
            _isPlaying: false,
            _currentRetryCount: 0,
            _checkInterval: null,
            _eventVideoEl: null,
            _boundVideoHandlers: null,
            _nextUnitPending: false,
            _chapterAdvanceTimes: 0,
            _cellData: {
                cells: 0,
                nCells: 0,
                currentCellIndex: 0,
                currentNCellIndex: 0,
                currentVideoTitle: "",
            },
            get cellData() {
                return this._cellData;
            },

            // ===== 新增：自动下一节的状态 =====
            _nextSectionPending: false,
            _nextSectionTimer: null,
            _nextSectionFailures: 0,
            _sidebarIndex: undefined,          // 已确认进入的教学点索引（记忆位置）
            _pendingSidebarIndex: null,        // 本次点击的目标索引（核对通过才提交）
            _lastAdvanceTs: 0,                 // 上次跳转时间（冷却用）
            _awaitingNewVideo: false,          // 正在等新视频出现（期间忽略旧视频的 ended）

            run() {
                console.log("%c=== 学习通自动刷课脚本 V3 优化版启动（含自动下一节）===", "color:#4CAF50;font-size:16px;font-weight:bold");
                this._nextUnitPending = false;
                this._chapterAdvanceTimes = 0;
                this._nextSectionPending = false;
                this._nextSectionFailures = 0;
                this._pendingSidebarIndex = null;
                this._lastAdvanceTs = 0;
                this._awaitingNewVideo = false;
                this._staleVideoKey = null;
                this._staleAt = 0;
                this._staleLogged = false;
                this._clickLadder = 0;
                this._skipCount = 0;
                this._ladderRestartUsed = false;
                this._destroyed = false;
                this._noVideoSince = 0;
                this._videoStepSince = 0;
                this._tryTimes = 0;
                this._getTreeContainer();
                this._initCellData();
                this._videoEl = null;
                this._getVideoEl();
                this._clearCheckInterval();
                this._bindStepNavigation();
                this._bindSidebarTracking();
                this._safe('初始化侧边栏位置', () => this._rememberInitialSidebarIndex());
                this._startWatchdog();
                this.play();
            },

            /*
             * 看门狗：兜住所有"卡住不动"的情况（不跳）。
             * 只要"视频已播完 / 播放器没了 / 播放停了"，而当前没有任何推进在排队，
             * 就主动触发一次。它是最后一道保险，正常情况下不会动作。
             */
            _startWatchdog() {
                if (this._watchdogTimer) return;
                this._watchdogTimer = setInterval(() => this._safe('看门狗', () => {
                    // 注意：这个脚本没有 running 字段（那是另一版的），不要用 it 做守卫，
                    // 否则整段看门狗永远不执行。用显式的停止标记。
                    if (this._destroyed) return;
                    if (this._nextSectionPending) return;              // 跳转中
                    if (this._awaitingNewVideo) return;                // 等新视频，play() 自己会重试
                    const last = this._lastAdvanceTs || 0;
                    if (last && (Date.now() - last) < (this.configs.minAdvanceIntervalMs + 3000)) return;  // 刚跳过，给点时间
                    const v = this._getVideoEl();
                    if (!v) {
                        /*
                         * 没有播放器。三种情况：
                         *  ① 章节测验 → 按配置跳过
                         *  ② 视频组件还在加载（步骤标题还是"视频"）→ 等，不要乱点
                         *  ③ 文档/图文步骤（如截图里 15.2 的"知识学习"）→ 宽限后推进，
                         *     否则脚本会永久停在这里（这是最容易漏掉的"不跳"）
                         */
                        if (this._isOnChapterTestStep() && this.configs.skipChapterTest) {
                            console.warn('%c[看门狗] 当前是章节测验步骤且没有播放器 → 主动跳到下一节', 'color:#FF9800');
                            this.nextSection('看门狗：测验步骤');
                            return;
                        }
                        if (this._currentStepTitle() === '视频' || this._currentStepTitle() === '2视频') {
                            /*
                             * 视频组件长时间没出现（你日志里 video.min.js 404 就是这种情况）。
                             * play() 内部的重试链一旦耗尽会"永久停止"，而这里只会干等 ——
                             * 所以超时后主动把重试次数清零并再试一次，给它一条恢复路径。
                             */
                            if (!this._videoStepSince) this._videoStepSince = Date.now();
                            const waited = Date.now() - this._videoStepSince;
                            if (waited >= this.configs.videoStepRetryMs) {
                                this._videoStepSince = Date.now();
                                console.warn(`%c[看门狗] 视频组件 ${Math.round(waited / 1000)}s 仍未出现 → 重试加载` +
                                    '（如果一直这样，多半是 player 资源 404）', 'color:#FF9800');
                                this._tryTimes = 0;
                                this.play();
                            }
                            return;   // 视频组件加载中，等它
                        }
                        this._videoStepSince = 0;
                        if (!this._noVideoSince) this._noVideoSince = Date.now();
                        const noVideoMs = Date.now() - this._noVideoSince;
                        if (noVideoMs >= this.configs.noVideoGraceMs) {
                            if (this.configs.autoAdvanceNoVideo) {
                                console.warn('%c[看门狗] 当前步骤没有视频（文档/图文），宽限期已到 → 推进到下一节' +
                                    '（注意：脚本不会替你做该文档的任务点）', 'color:#FF9800');
                                this.nextSection('看门狗：无视频步骤');
                            } else {
                                console.warn('%c[看门狗] 当前步骤没有视频，且 autoAdvanceNoVideo=false → 停在这里等你手动处理',
                                    'color:#FF9800');
                            }
                        }
                        return;
                    }
                    this._noVideoSince = 0;
                    this._videoStepSince = 0;
                    if (this._isAtEndish(v) && !this._isPlaying) {
                        console.warn('%c[看门狗] 视频已播完但没有任何推进在排队 → 主动触发下一节', 'color:#FF9800');
                        this.nextSection('看门狗');
                        return;
                    }
                    if (!this._isPlaying && v.paused && v.readyState > 0) {
                        console.log('%c[看门狗] 播放已停止且无推进在排队 → 续播', 'color:#607D8B');
                        this.play();
                    }
                }), this.configs.watchdogIntervalMs);
            },

            /*
             * 一行式诊断。卡住/跳错时执行 app.diagnoseAdvance()，把输出发我。
             * 这里只打印**事实**，不做判断。
             */
            diagnoseAdvance() {
                const nodes = this._sidebarNodes();
                const detected = this._detectedSidebarIndex(nodes);
                const v = this._getVideoEl();
                const lines = [];
                lines.push('=== 自动下一节诊断 ===');
                lines.push('地址: ' + location.href);
                lines.push('侧边栏节点数: ' + nodes.length);
                lines.push('唯一高亮索引: ' + (detected >= 0 ? (detected + 1) : '无（没有高亮，或高亮命中多个）'));
                lines.push('记忆位置: ' + (typeof this._sidebarIndex === 'number' ? (this._sidebarIndex + 1) : '无'));
                lines.push('视频: ' + (v ? ('time=' + Math.round(Number(v.currentTime) || 0) + '/' +
                    Math.round(Number(v.duration) || 0) + ' ended=' + v.ended + ' paused=' + v.paused +
                    ' src=' + String(v.currentSrc || v.src || '').slice(0, 80)) : '未找到'));
                lines.push('状态: isPlaying=' + this._isPlaying +
                    ' pending=' + this._nextSectionPending +
                    ' awaitingNewVideo=' + this._awaitingNewVideo +
                    ' failures=' + this._nextSectionFailures +
                    ' ladder=' + (this._clickLadder || 0) +
                    ' skips=' + (this._skipCount || 0));
                lines.push('--- 前 12 个节点（[当前]=高亮）---');
                nodes.slice(0, 12).forEach((n, i) => {
                    lines.push('  ' + (i + 1) + '. ' + (n.active ? '[当前] ' : '') + n.title);
                    (n.clickCandidates || []).forEach((c, ci) => {
                        const el = c.el;
                        const attr = (name) => {
                            const v = el && el.getAttribute ? el.getAttribute(name) : null;
                            return v ? String(v).replace(/\s+/g, ' ').slice(0, 90) : '';
                        };
                        const sig = attr('onclick') || (attr('href') ? 'href=' + attr('href') : '');
                        lines.push('       ' + (ci === 0 ? '★' : (ci + 1) + '.') + ' ' + c.desc +
                            (sig ? '  →  ' + sig : '  →  （无 onclick/href）'));
                    });
                });
                const text = lines.join('\n');
                console.log(text);
                try { copy(text); console.log('（已复制到剪贴板）'); } catch (e) { /* ignore */ }
                return text;
            },

            _rememberInitialSidebarIndex() {
                const nodes = this._sidebarNodes();
                if (!nodes.length) return;
                const detected = this._detectedSidebarIndex(nodes);
                if (detected >= 0) {
                    this._sidebarIndex = detected;
                    console.log(`%c[跳转] 初始位置：第 ${detected + 1}/${nodes.length} 个教学点「${nodes[detected].title}」`,
                        'color:#607D8B');
                } else {
                    console.log(`%c[跳转] 侧边栏 ${nodes.length} 个教学点，但当前高亮不唯一/识别不到 → 首次跳转将改用「下一节」按钮`,
                        'color:#607D8B');
                }
            },

            /*
             * 监听侧边栏点击：不管是我们点的还是用户手点的，
             * 都把"最近一次点的是第几个教学点"记下来，避免位置漂移导致跳回上一节。
             */
            _bindSidebarTracking() {
                if (this._sidebarTrackingBound) return;
                this._sidebarTrackingBound = true;
                $(document).off('click.xuexitongSidebar').on('click.xuexitongSidebar', (e) => {
                    this._safe('侧边栏点击跟踪', () => {
                        // 脚本自己点的忽略：位置只在"核对通过"后提交，
                        // 否则点击失败也会把位置推进一格，下一次就会漏掉一节（表现为"跳错"）。
                        if (this._selfClicking) return;
                        const target = e.target;
                        if (!target || !this.configs.sidebarIndexRemember) return;
                        const nodes = this._sidebarNodes();
                        for (let i = 0; i < nodes.length; i++) {
                            if (nodes[i].el === target || nodes[i].el.contains(target)) {
                                if (this._sidebarIndex !== i) {
                                    console.log(`%c[跳转] 记录位置：第 ${i + 1}/${nodes.length} 个教学点`, 'color:#607D8B');
                                }
                                this._sidebarIndex = i;
                                return;
                            }
                        }
                    });
                });
            },

            /* ================================================================
             * ===== 安全执行包装：脚本自己绝不抛出未捕获异常 =====
             * DevTools 打开「Pause on exceptions」时，任何未捕获异常都会让页面停在
             * "已在调试程序中暂停"，点恢复后又被下一次异常断住。
             * 进入章节测验时目录结构会变化（#coursetree 可能消失），
             * 所以所有定时器/事件回调都必须包起来。
             * ================================================================ */
            _safe(label, fn) {
                try {
                    return fn();
                } catch (e) {
                    this._safeErrorCount = (this._safeErrorCount || 0) + 1;
                    if (this._safeErrorCount <= 5) {
                        console.warn(`%c[学习通] ${label} 出错（已吞掉，不影响继续运行）：${e && e.message}`,
                            'color:#FF9800');
                    }
                    return null;
                }
            },

            /* ================================================================
             * ===== 新增：右侧目录（侧边栏）节点跳转 =====
             * 目的：视频播完后**直接点下一节的教学点节点**，让页面进入下一节视频，
             *       而不是进入本节的"章节测验"步骤——从而根本不触发测验页的反调试。
             *
             * 兼容三种目录结构：
             *   A 新结构：#coursetree .cells > .ncells > h4(.currents) + a
             *   B 旧结构：#coursetree > ul > li > .posCatalog_select
             *   C 兜底：  #coursetree 里任何"带标题链接、且内部不再套教学点"的行
             *
             * 关键教训（你 10-23 的日志）：
             *   ① 用"后代里含 current/active 子串"判断高亮 → 几乎每行都命中 →
             *      永远定位到第 1 个节点 → 反复点同一个节点（"原地跳跃"）。
             *      现在只认**类名 token 精确匹配**（current/currents/active/…），
             *      且**只有唯一命中时才采信**。
             *   ② 记忆位置优先于"识别出来的位置"：我们点过哪个节点是确定的，
             *      识别结果可能错；两者都不可靠时**不猜**，回退到「下一节」按钮。
             *   ③ 位置只允许**单调前进**，绝不往回跳。
             * ================================================================ */

            // 类名是否是"当前/选中"标记（按空白分隔的 token 精确匹配）
            _classIsActive(cls) {
                if (!cls) return false;
                return String(cls).split(/\s+/).some(function (t) {
                    return /^(current|currents|active|selected|checked|cur|now|on)$/i.test(t);
                });
            },

            // 强信号：行本身，或行的标题元素（h3/h4/a/.posCatalog_name）带当前标记
            _isStrongActive(el) {
                const $el = $(el);
                if (this._classIsActive($el.attr('class'))) return true;
                const $title = $el.find('h3, h4, a, .posCatalog_name').first();
                return $title.length ? this._classIsActive($title.attr('class')) : false;
            },

            // 收集侧边栏里的教学点节点（只取最内层的"行"）
            _sidebarNodes() {
                const $tree = $('#coursetree');
                if (!$tree.length) return [];

                let $rows = $tree.find('div.ncells');
                if (!$rows.length) $rows = $tree.find('.posCatalog_select:not(.firstLayer)');
                if (!$rows.length) {
                    // 兜底 C：带标题链接、本身不是章节分组的行
                    $rows = $tree.find('li, div').filter(function () {
                        const $r = $(this);
                        if (!$r.find('a, .posCatalog_name, h4').length) return false;
                        // 内部还套着教学点 → 是容器，不是行
                        if ($r.find('div.ncells, .posCatalog_select').length) return false;
                        return true;
                    });
                }

                const els = $rows.toArray();
                const nodes = [];
                for (let i = 0; i < els.length; i++) {
                    const el = els[i];
                    const $el = $(el);
                    // 去掉"内部还套着其它候选行"的容器
                    let isContainer = false;
                    for (let j = 0; j < els.length; j++) {
                        if (j !== i && els[j] !== el && el.contains(els[j])) { isContainer = true; break; }
                    }
                    if (isContainer) continue;

                    /*
                     * 点击候选阶梯。按 10-24 的 DevTools 实测结构（真实 DOM）排优先级：
                     *
                     *   <h4 id="cur…">
                     *     <span style="cursor:pointer" onclick="getTeacherAjax(6个参数)">   ← 页面明确标为可点击
                     *     <input.jobUnfinishCount><span.jobCount>
                     *     <a href="javascript:getTeacherAjax(4个参数)" title="标题">        ← 标题链接（签名不同！）
                     *
                     * 那个带 cursor:pointer 的 span 是页面自己标为"点击进入"的元素，
                     * 而 <a> 的 getTeacherAjax 参数签名完全不同（少两个参数），很可能不是"切小节"那条分支
                     * ——优先点 <a> 可能就是"点了却在原地"的原因（这条是依据 DOM 的推断，未实测确认）。
                     */
                    const $explicit = $el.find('[onclick*="getTeacherAjax"]').filter(function () {
                        const st = String($(this).attr('style') || '');
                        return /cursor\s*:\s*pointer/i.test(st) || !$(this).find('a').length;
                    }).first();
                    const clickCandidates = [];
                    [[$explicit, 'span[onclick=getTeacherAjax]（页面标注的可点元素）'],
                     [$el.find('[onclick*="getTeacherAjax"]').first(), '[onclick*=getTeacherAjax]'],
                     [$el.find('a').first(), 'a（链接）'],
                     [$el.find('h4').first(), 'h4（标题）'],
                     [$el.find('.posCatalog_name').first(), '.posCatalog_name'],
                     [$el, '整行']].forEach((pair) => {
                        const $c = pair[0];
                        if ($c && $c.length && clickCandidates.every((x) => x.el !== $c.get(0))) {
                            clickCandidates.push({ el: $c.get(0), desc: pair[1] });
                        }
                    });

                    let $click = $el.find('a').first();
                    if (!$click.length) $click = $el.find('h4').first();
                    if (!$click.length) $click = $el.find('.posCatalog_name').first();
                    if (!$click.length) $click = $el;

                    nodes.push({
                        el: el,
                        clickEl: $click.get(0),
                        clickCandidates: clickCandidates,
                        title: this._sidebarNodeTitle($el),
                        active: this._isStrongActive(el)
                    });
                }
                return nodes;
            },

            /*
             * 识别"当前在第几个教学点"。
             * 只有**唯一一个**节点带当前标记时才采信；多个命中一律视为不可信（返回 -1），
             * 因为那说明这个类名被复用了——这正是上次"原地跳跃"的原因。
             */
            _detectedSidebarIndex(nodes) {
                const hits = [];
                for (let i = 0; i < nodes.length; i++) if (nodes[i].active) hits.push(i);
                return hits.length === 1 ? hits[0] : -1;
            },

            /*
             * 解析"当前在第几个教学点"，返回 { index, remembered, detected, ahead, lagging }。
             *
             * 关键教训（10-24 诊断：记忆位置=45、唯一高亮=45，但"每个视频都会先原地跳一次"）：
             *   ① 上一次跳转后，**平台自己又前进了一节** → 页面在 N+1，记忆仍停在 N；
             *      下一次 target = N+1 = 当前这一节 → 点它就是原地重载。
             *   ② 刚点完、页面高亮还没刷新时，高亮会**滞后**在 N-1；
             *      这时盲信高亮，target 又会落到当前这一节 → 同样原地跳。
             * 因此：
             *   高亮 > 记忆 → 页面确实前进了（ahead=true，本轮不要点）
             *   高亮 < 记忆 → 高亮滞后（lagging=true，按记忆位置走）
             *   相等       → 一致
             */
            _resolveSidebarPosition(nodes) {
                const remembered = (typeof this._sidebarIndex === 'number') ? this._sidebarIndex : -1;
                const detected = this._detectedSidebarIndex(nodes);
                if (detected >= 0 && remembered >= 0) {
                    if (detected > remembered) {
                        return { index: detected, remembered, detected, ahead: true, lagging: false };
                    }
                    if (detected < remembered) {
                        return { index: remembered, remembered, detected, ahead: false, lagging: true };
                    }
                    return { index: remembered, remembered, detected, ahead: false, lagging: false };
                }
                if (detected >= 0) return { index: detected, remembered, detected, ahead: false, lagging: false };
                return { index: remembered, remembered, detected, ahead: false, lagging: false };
            },

            /*
             * 点侧边栏里的"下一个教学点"。
             * 返回：true=已点击 / 'already-ahead'=页面已自己前进，不必点 / false=点不了
             */
            _clickNextSidebarNode() {
                const nodes = this._sidebarNodes();
                if (!nodes.length) {
                    console.warn('%c[跳转] 侧边栏里没找到可用的教学点节点（#coursetree 结构不认识）', 'color:#FF9800');
                    return false;
                }
                const pos = this._resolveSidebarPosition(nodes);

                if (pos.ahead) {
                    // 页面已自己前进 → 本轮绝不能再点，否则会多跳一节（表现就是"先原地跳一次"）
                    this._sidebarIndex = pos.index;
                    console.log(`%c[跳转] 页面已自己前进到第 ${pos.index + 1}/${nodes.length} 个教学点` +
                        `（记忆是第 ${pos.remembered + 1} 个）→ 本轮不点击，直接继续`, 'color:#4CAF50');
                    return 'already-ahead';
                }

                if (pos.index < 0) {
                    console.warn('%c[跳转] 无法确定当前在第几个教学点（高亮不可信且无记忆位置）→ 改用「下一节」按钮，不猜',
                        'color:#FF9800');
                    return false;
                }
                if (pos.lagging) {
                    console.log(`%c[跳转] 高亮(第${pos.detected + 1})滞后于记忆(第${pos.remembered + 1})，按记忆位置继续`,
                        'color:#8b949e');
                }
                this._sidebarIndex = pos.index;
                const target = pos.index + 1;
                if (target >= nodes.length) {
                    console.log('%c[跳转] 侧边栏已经是最后一个教学点，没有下一节了', 'color:#4CAF50');
                    return false;
                }
                // 单调前进：目标绝不能小于等于当前位置
                if (typeof this._sidebarIndex === 'number' && target <= this._sidebarIndex) {
                    console.warn('%c[跳转] 目标位置没有前进，放弃这次跳转（避免原地跳跃/往回跳）', 'color:#FF9800');
                    return false;
                }
                this._pendingSidebarIndex = target;
                this._lastSidebarTarget = target;
                const node = nodes[target];
                const cands = node.clickCandidates || [{ el: node.clickEl, desc: 'clickEl' }];
                const ladder = Math.min(this._clickLadder || 0, cands.length - 1);
                const cand = cands[ladder];
                console.log(`%c[跳转] 侧边栏第 ${target + 1}/${nodes.length} 个教学点：${node.title}` +
                    (ladder > 0 ? `（第 ${ladder + 1} 次尝试，点 ${cand.desc}）` : ''),
                    'color:#2196F3;font-weight:bold');
                return this._clickElement(cand.el, `侧边栏教学点「${node.title}」（${cand.desc}）`);
            },

            _sidebarNodeTitle($el) {
                let t = '';
                const $a = $el.find('a').first();
                if ($a.length) t = $a.text();
                if (!t) {
                    const $h = $el.find('h4, .posCatalog_name').first();
                    t = $h.length ? $h.text() : $el.text();
                }
                // 真实页面 h4 文本形如 "2 1.1 习近平新时代…"：去掉开头的任务点数字
                return String(t || '').replace(/\s+/g, '').replace(/^\d{1,3}(?=[\u4e00-\u9fa5])/, '');
            },

            /*
             * 派发点击。
             * 只派发**一个 click** —— 原脚本 V3 就是这么点的（`el.dispatchEvent(new MouseEvent("click"))`）。
             * 我上一版额外派发了 mousedown/mouseup：如果页面在 mouseup 和 click 上各绑了一次处理，
             * 就会**前进两节**（"点 1.4 却落在 2.1"很可能就是这样，但这条是推断，不是实测结论）。
             * _selfClicking 标记用于让"位置跟踪"忽略脚本自己产生的点击。
             */
            _clickElement(el, label) {
                if (!el) return false;
                try {
                    this._selfClicking = true;
                    try {
                        el.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window }));
                    } finally {
                        // 事件派发是同步的，位置跟踪会在上面这次 dispatch 里同步执行完
                        setTimeout(() => { this._selfClicking = false; }, 0);
                    }
                    console.log(`%c[跳转] 已点击${label}`, 'color:#2196F3');
                    return true;
                } catch (e) {
                    console.warn(`%c[跳转] 点击${label}失败：${e && e.message}`, 'color:#FF9800');
                    return false;
                }
            },

            // 当前是否停在"章节测验"步骤
            _isOnChapterTestStep() {
                if (this._isChapterTest()) return true;
                // 有些课没有 .prev_title，用页签高亮判断
                const activeTab = $('.prev_white.on, .prev_white.active, [class*="prev_white"][class*="on"]')
                    .filter(':visible').first();
                const text = activeTab.length ? ($(activeTab).text() || '').replace(/\s+/g, '') : '';
                return /章节测验|测验/.test(text);
            },

            /* ================================================================
             * ===== 视频身份与"是否已播完"判定 =====
             * 之前用布尔标记 _awaitingNewVideo 判断"在等新视频"，但它只在 play 事件里清除，
             * 而等待期间又不绑定事件 → 永久卡死（你日志里那 12 次"正在等待新视频"）。
             * 改为记录**旧视频的身份**：只有"还是那个旧视频、且它已播完"才等待；
             * 一旦发现视频身份变了（新视频），立刻继续。
             * ================================================================ */
            _videoKey(v) {
                if (!v) return '';
                return String(v.currentSrc || v.src || '') + '#' + Math.round(Number(v.duration) || 0);
            },

            _isAtEndish(v) {
                if (!v) return false;
                if (v.ended) return true;
                const d = Number(v.duration);
                const t = Number(v.currentTime);
                return isFinite(d) && d > 0 && isFinite(t) && t >= d - 1;
            },

            // 跳转前记录"旧视频是谁"，用于之后识别"有没有换新视频"
            _markStaleVideo() {
                this._staleVideoKey = this._videoKey(this._getVideoEl());
                this._staleAt = Date.now();
                this._staleLogged = false;
            },

            /*
             * 播放前检查：如果找到的还是"那个已播完的旧视频"，就等新视频。
             * 返回 true 表示"本次不要播放"（已安排重试）。
             * 有 15 秒硬超时：超过就不再等（否则页面不换视频时脚本会永久卡住）。
             */
            _shouldWaitForNewVideo(el) {
                if (!el) return false;
                const key = this._videoKey(el);
                const staleKey = this._staleVideoKey;
                if (!staleKey) return false;

                if (key !== staleKey) {
                    // 已经是新视频了 → 解除等待，正常播放
                    console.log('%c[自动下一节] 新视频已就绪', 'color:#4CAF50');
                    this._staleVideoKey = null;
                    this._awaitingNewVideo = false;
                    this._staleLogged = false;
                    return false;
                }
                if (!this._isAtEndish(el)) {
                    // 同一个视频但又可以播了（例如被重置）→ 照常播
                    this._staleVideoKey = null;
                    this._awaitingNewVideo = false;
                    return false;
                }
                // 还是旧视频且已播完
                if (Date.now() - (this._staleAt || 0) > this.configs.newVideoTimeoutMs) {
                    console.warn('%c[自动下一节] 等待新视频超时（' + Math.round(this.configs.newVideoTimeoutMs / 1000) +
                        's），不再等待，按当前视频继续', 'color:#FF9800');
                    this._staleVideoKey = null;
                    this._awaitingNewVideo = false;
                    return false;
                }
                this._awaitingNewVideo = true;
                if (!this._staleLogged) {
                    this._staleLogged = true;   // 只打印一次，避免刷屏
                    console.log('%c[自动下一节] 正在等待新视频加载，先不播放旧视频（避免原地重播）', 'color:#8b949e');
                }
                setTimeout(() => this._safe('等待新视频后重试播放', () => this.play()), 1500);
                return true;
            },

            /* ================================================================
             * ===== 新增：自动下一节（点页面上的「下一节」按钮）=====
             * ================================================================ */

            // 找到"可见"的下一节按钮；找不到返回 null
            _findNextSectionButton() {
                const selectors = this.configs.nextButtonSelectors || [];
                for (let i = 0; i < selectors.length; i++) {
                    let $visible;
                    try {
                        const $cands = $(selectors[i]);
                        if (!$cands.length) continue;
                        $visible = $cands.filter(':visible');
                    } catch (e) {
                        // :visible 在极少数跨 frame 场景下可能抛错，跳过这个选择器即可
                        continue;
                    }
                    if (!$visible.length) continue;
                    // 逐个挑：跳过 disabled 的
                    for (let j = 0; j < $visible.length; j++) {
                        const el = $visible.get(j);
                        const cls = String($(el).attr('class') || '');
                        if (/disabled/i.test(cls)) continue;
                        return el;
                    }
                }
                return null;
            },

            _describeEl(el) {
                if (!el) return '(空)';
                let s = el.tagName ? el.tagName.toLowerCase() : '?';
                if (el.id) s += '#' + el.id;
                const cls = el.getAttribute && el.getAttribute('class');
                if (cls) s += '.' + String(cls).trim().split(/\s+/).slice(0, 3).join('.');
                return s;
            },

            // 正文长度（排除 script/style，避免把脚本自己插入的节点算进去）
            _pageTextLength() {
                let n = 0;
                const walk = (node) => {
                    if (!node) return;
                    if (node.nodeType === 3) { n += (node.nodeValue || '').length; return; }
                    if (node.nodeType !== 1) return;
                    const tag = node.tagName;
                    if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'NOSCRIPT') return;
                    const kids = node.childNodes;
                    for (let i = 0; i < kids.length; i++) walk(kids[i]);
                };
                walk(document.body);
                return n;
            },

            // 记录"当前是第几节"的快照，用于判断点击后是否真的前进了
            _sectionSnapshot() {
                const v = this._getVideoEl();
                const nodes = this._sidebarNodes();
                return {
                    src: v ? String(v.currentSrc || v.src || '') : '',
                    dur: v ? Math.round(Number(v.duration) || 0) : 0,
                    time: v ? Math.round(Number(v.currentTime) || 0) : -1,
                    hasVideo: !!v,
                    step: this._currentStepTitle(),
                    activeIdx: this._detectedSidebarIndex(nodes),
                    nodeCount: nodes.length,
                    len: this._pageTextLength()
                };
            },

            /*
             * 判断"是否真的进入了下一节"。
             * 只认硬信号：换了视频地址 / 播放位置被重置 / 步骤变了 / 侧边栏高亮换了节点。
             *
             * 注意"视频元素消失"的处理：页面重载播放器时 video 会短暂消失，
             * 这**不算**已前进——否则会误判成功、提交错位置，然后下一次又原地跳。
             * 这种情况交给 _verifyAdvance 的"延长等待"处理。
             */
            _sectionChanged(before) {
                const now = this._sectionSnapshot();
                if (before.hasVideo && !now.hasVideo) return false;               // 播放器重载中，不算前进
                if (before.hasVideo && now.hasVideo && before.src !== now.src) return true;   // 换了视频地址
                if (before.hasVideo && now.hasVideo && before.dur !== now.dur) return true;   // 换成不同时长的视频
                if (before.hasVideo && now.hasVideo &&
                    before.time >= 1 && now.time < before.time - 1) return true;  // 播放位置被重置（新视频从头播）
                if (!before.hasVideo && now.hasVideo) return true;                // 从"无视频"变成"有视频"（测验→视频）
                if (before.step && now.step && before.step !== now.step) return true;
                if (before.activeIdx >= 0 && now.activeIdx >= 0 &&
                    before.activeIdx !== now.activeIdx) return true;              // 侧边栏高亮换节点了
                if (!before.hasVideo && !now.hasVideo &&
                    Math.abs(before.len - now.len) > 500) return true;            // 都没有视频时才看正文长度
                return false;
            },

            /*
             * 自动下一节。
             * 路径优先级：侧边栏下一个教学点 → 可见的「下一节」按钮 → 原脚本目录节点。
             * 每次动作都核对是否真的前进了；连续失败判定末尾并停止。
             * 有"最小间隔"冷却：防止旧的 ended 事件 / 监控回调触发第二次跳转（会跳错）。
             */
            nextSection(reason) {
                // destroy 之后一律不动作（否则调 app.nextSection() 还会去点页面，属于残留行为）
                if (this._destroyed) {
                    console.log('%c[自动下一节] 脚本已 destroy，忽略本次调用', 'color:#8b949e');
                    return false;
                }
                if (!this.configs.autoNextSection) {
                    this.nextUnit();
                    return false;
                }
                if (this._nextSectionPending) {
                    console.warn('%c已有"下一节"操作正在进行，忽略重复请求', 'color:#FF9800');
                    return false;
                }
                // 安全兜底："等待新视频"如果超时（新视频一直没出现），自动解除，别把脚本卡死
                if (this._awaitingNewVideo && this._lastAdvanceTs &&
                    (Date.now() - this._lastAdvanceTs) > 20000) {
                    this._awaitingNewVideo = false;
                    console.log('%c[自动下一节] 等待新视频超时 20s，解除等待继续尝试', 'color:#FF9800');
                }
                // 冷却：两次跳转之间至少间隔 minAdvanceIntervalMs
                const lastTs = this._lastAdvanceTs || 0;
                if (lastTs && (Date.now() - lastTs) < this.configs.minAdvanceIntervalMs) {
                    const waitMs = this.configs.minAdvanceIntervalMs - (Date.now() - lastTs) + 200;
                    console.log(`%c[自动下一节] 距离上次跳转仅 ${Date.now() - lastTs}ms，${Math.round(waitMs / 100) / 10}s 后重试（防重复跳转）`,
                        'color:#8b949e');
                    // 必须安排重试，否则这次请求被丢掉就再也没人触发了
                    setTimeout(() => this._safe('冷却后重试下一节', () => this.nextSection(reason)), waitMs);
                    return false;
                }

                if (this._nextSectionFailures >= this.configs.maxNextFailures) {
                    console.log('%c=====================================', 'color:#4CAF50;font-size:16px');
                    console.log('%c===== 已到课程末尾（或页面不再前进），停止自动连播 =====', 'color:#4CAF50;font-size:16px;font-weight:bold');
                    console.log('%c=====================================', 'color:#4CAF50;font-size:16px');
                    return false;
                }

                /*
                 * 关键顺序：**先拍快照、先记旧视频身份，再点击**。
                 * 之前是先点再拍 → 页面瞬间跳转时变成"新状态 vs 新状态"，
                 * 既会误判"没变化"，又会把新视频当成旧视频（于是永远在等新视频）。
                 */
                this._nextSectionPending = true;
                this._clearCheckInterval();
                this._isPlaying = false;

                const before = this._sectionSnapshot();
                this._markStaleVideo();
                this._lastAdvanceTs = Date.now();
                this._awaitingNewVideo = true;

                /*
                 * 两条路径，优先走侧边栏——因为「下一节」按钮有可能把页面带到
                 * 本节的"章节测验"步骤，而测验页有平台反调试。
                 * 直接点右侧目录里的下一个教学点，页面会停在下一节的视频步骤。
                 */
                let usedSidebar = false;
                let btn = null;
                this._pendingSidebarIndex = null;
                if (this.configs.preferSidebarNode) {
                    const r = this._clickNextSidebarNode();
                    if (r === 'already-ahead') {
                        /*
                         * 平台自己已经前进了一节（页面的高亮比脚本记忆更靠前）。
                         * 这时绝对不能再点：再点就会把"当前这一节"重新载入一次——正是你看到的
                         * "每个视频都会先原地跳一次"。直接接管新视频即可。
                         */
                        this._nextSectionPending = false;
                        this._awaitingNewVideo = false;
                        this._staleVideoKey = null;
                        this._lastAdvanceTs = Date.now();
                        this._nextSectionFailures = 0;
                        console.log('%c[自动下一节] 页面已自行前进 → 本轮不点击，直接接管新视频', 'color:#4CAF50');
                        this._videoEl = null;
                        setTimeout(() => this._safe('接管已前进的新视频', () => this.play()), 600);
                        return true;
                    }
                    usedSidebar = !!r;
                }
                if (!usedSidebar) {
                    btn = this._findNextSectionButton();
                    if (!btn) {
                        console.warn('%c既没找到可点的侧边栏教学点，也没找到可见的「下一节」按钮，改用原脚本的目录节点切换', 'color:#FF9800');
                        // 撤销本次跳转的全部状态，避免冷却/等待把后续卡住
                        this._nextSectionPending = false;
                        this._awaitingNewVideo = false;
                        this._staleVideoKey = null;
                        this._lastAdvanceTs = 0;
                        this.nextUnit();
                        return false;
                    }
                }

                if (usedSidebar) {
                    console.log(`%c[自动下一节] ${reason || '播放结束'} → 已点侧边栏下一节（跳过本节测验）`,
                        'color:#2196F3;font-weight:bold');
                } else {
                    console.log(`%c[自动下一节] ${reason || '播放结束'} → 点击「下一节」按钮 (${this._describeEl(btn)})`,
                        'color:#2196F3;font-weight:bold');
                    try {
                        btn.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window }));
                    } catch (e) {
                        console.error('[自动下一节] 点击失败：', e);
                        this._nextSectionPending = false;
                        this._awaitingNewVideo = false;
                        this._staleVideoKey = null;
                        this.nextUnit();
                        return false;
                    }
                }

                this._nextSectionTimer = setTimeout(() => this._safe('自动下一节的核对', () => {
                    this._verifyAdvance(before, { usedSidebar: usedSidebar, extends: 0 });
                }), this.configs.nextSwitchWaitMs);

                return true;
            },

            /*
             * 核对"是否真的进入了下一节"。
             * 关键：如果页面还在加载（播放器还没就绪），**不要重复点击**，而是延长等待。
             * 你日志里有 video.min.js 404、播放器重载，5 秒核对太早 → 被判失败 → 重试又点同一个节点
             * → 看起来就是"先原地跳一次"。延长等待能直接消掉这个现象。
             */
            _verifyAdvance(before, ctx) {
                this._nextSectionTimer = null;
                const changed = this._sectionChanged(before);

                if (changed) {
                    this._nextSectionPending = false;
                    this._nextSectionFailures = 0;
                    this._clickLadder = 0;
                    this._skipCount = 0;
                    this._ladderRestartUsed = false;
                    if (ctx && ctx.usedSidebar && typeof this._pendingSidebarIndex === 'number') {
                        this._sidebarIndex = this._pendingSidebarIndex;
                        this._pendingSidebarIndex = null;
                        console.log(`%c[跳转] 已确认进入第 ${this._sidebarIndex + 1} 个教学点`, 'color:#4CAF50');
                    }
                    /*
                     * 位置校准：只接受"前进不超过 1 格"的校正。
                     * 无条件以高亮为准的话，高亮一旦滞后就会把位置往回改 → 下次跳回上一节。
                     */
                    try {
                        const nodes = this._sidebarNodes();
                        const detected = this._detectedSidebarIndex(nodes);
                        if (detected >= 0 && typeof this._sidebarIndex === 'number' && detected !== this._sidebarIndex) {
                            if (detected > this._sidebarIndex && detected <= this._sidebarIndex + 1) {
                                console.log(`%c[跳转] 位置校准：按页面高亮前进到第 ${detected + 1}/${nodes.length} 个`,
                                    'color:#8b949e');
                                this._sidebarIndex = detected;
                            } else {
                                console.warn(`%c[跳转] 高亮位置(第${detected + 1})与记忆位置(第${this._sidebarIndex + 1})差异过大，` +
                                    '不作校正（避免往回跳/漏跳）', 'color:#FF9800');
                            }
                        }
                    } catch (e) { /* ignore */ }
                    console.log('%c[自动下一节] 已进入下一节', 'color:#4CAF50;font-weight:bold');
                    this._videoEl = null;
                    this._isPlaying = false;
                    setTimeout(() => this._safe('接管新小节', () => {
                        this._initCellData();
                        if (this.configs.autoplay) this.play();
                    }), 1200);
                    return;
                }

                // 没变化：先判断是不是"页面还在加载"，是的话延长等待、不要重复点击
                const v = this._getVideoEl();
                const loading = !v || v.readyState === 0;
                const extendsCount = (ctx && ctx.extends) || 0;
                if (loading && extendsCount < 3) {
                    ctx.extends = extendsCount + 1;
                    console.log(`%c[自动下一节] 播放器还没就绪，延长等待（${ctx.extends}/3），不重复点击`, 'color:#8b949e');
                    this._nextSectionTimer = setTimeout(() => this._safe('延长等待后核对', () => {
                        this._verifyAdvance(before, ctx);
                    }), 3000);
                    return;
                }

                this._nextSectionPending = false;
                this._pendingSidebarIndex = null;
                this._staleVideoKey = null;
                this._staleLogged = false;
                this._nextSectionFailures++;
                console.warn(`%c[自动下一节] 点击后页面没有变化（${this._nextSectionFailures}/${this.configs.maxNextFailures}）`,
                    'color:#FF9800');

                /*
                 * 两条自适应策略（应对"结构不确定"）：
                 *  A. 换一个点击目标再试（页面标注的可点 span → <a> → h4 → 整行）
                 *  B. 阶梯全试完：先用**更长等待**重试同一节点（多半是时机问题），
                 *     只有连续两轮都不行才跳过它（避免把正常教学点漏掉一整节）
                 */
                if (ctx && ctx.usedSidebar) {
                    const target = this._lastSidebarTarget;
                    const nodes = this._sidebarNodes();
                    const node = (typeof target === 'number' && nodes[target]) ? nodes[target] : null;
                    const candCount = node && node.clickCandidates ? node.clickCandidates.length : 1;
                    const ladder = this._clickLadder || 0;
                    const rollback = () => {
                        if (typeof this._sidebarIndex === 'number' && typeof target === 'number' &&
                            target <= this._sidebarIndex + 1) {
                            this._sidebarIndex = Math.max(0, target - 1);
                        }
                    };
                    if (ladder + 1 < candCount) {
                        this._clickLadder = ladder + 1;
                        const nextCand = node.clickCandidates[ladder + 1];
                        console.log(`%c[自动下一节] 换个点击目标重试该节点：${nextCand.desc}`, 'color:#607D8B');
                        rollback();
                        this._awaitingNewVideo = false;
                        setTimeout(() => this._safe('换点击目标重试', () => this.nextSection('换目标重试')), 1500);
                        return;
                    }
                    // 阶梯用尽：先用更长等待重来一次（不跳过、不漏节）
                    if (!this._ladderRestartUsed) {
                        this._ladderRestartUsed = true;
                        this._clickLadder = 0;
                        rollback();
                        this._awaitingNewVideo = false;
                        console.warn('%c[自动下一节] 所有点击方式都没生效 → 先用更长等待重试同一节点（不跳过）',
                            'color:#FF9800');
                        setTimeout(() => this._safe('加长等待重试', () => this.nextSection('加长等待重试')), 3500);
                        return;
                    }
                    // 仍然不行 → 才跳过
                    this._ladderRestartUsed = false;
                    this._skipCount = (this._skipCount || 0) + 1;
                    if (this._skipCount <= (this.configs.maxSidebarSkips || 5) && typeof target === 'number') {
                        console.warn(`%c[自动下一节] 该节点点了 ${candCount} 种方式、并加长等待重试过，仍没反应，` +
                            `判定它不是可跳转教学点，跳过它（已跳过 ${this._skipCount} 个）`, 'color:#FF9800');
                        this._sidebarIndex = target;
                        this._clickLadder = 0;
                        this._awaitingNewVideo = false;
                        setTimeout(() => this._safe('跳过节点后重试', () => this.nextSection('跳过节点')), 1500);
                        return;
                    }
                }

                if (this._nextSectionFailures >= this.configs.maxNextFailures) {
                    console.log('%c=====================================', 'color:#4CAF50;font-size:16px');
                    console.log('%c===== 判定已到课程末尾，停止自动连播 =====', 'color:#4CAF50;font-size:16px;font-weight:bold');
                    console.log('%c=====================================', 'color:#4CAF50;font-size:16px');
                    return;
                }
                console.log('%c[自动下一节] 稍后重试', 'color:#607D8B');
                this._awaitingNewVideo = false;
                setTimeout(() => this._safe('延迟重试下一节', () => this.nextSection('重试')), 1500);
            },

            /* ================================================================
             * ===== 以下为原脚本原有功能，未改动逻辑 =====
             * ================================================================ */

            nextUnit() {
                if (this._destroyed) {
                    console.log('%c[目录切换] 脚本已 destroy，忽略本次调用', 'color:#8b949e');
                    return;
                }
                if (this._nextUnitPending) {
                    console.warn('%c已有小节切换正在进行，忽略重复请求', 'color:#FF9800');
                    return;
                }
                this._nextUnitPending = true;
                this._clearCheckInterval();
                console.log("%c=== 准备切换到下一小节（目录节点）===", "color:#2196F3;font-size:14px");
                try {
                    const el = this._getTreeContainer();
                    if (!el) {
                        console.warn('%c当前页面没有课程目录，无法用目录节点切换（不做任何点击）', 'color:#FF9800');
                        this._nextUnitPending = false;
                        return;
                    }
                    const cells = el.children("ul").children("li");
                    const nCells = $(cells.get(this._cellData.currentCellIndex)).find('.posCatalog_select:not(.firstLayer)');

                    if (nCells.length > this._cellData.currentNCellIndex + 1) {
                        const nextNIndex = this._cellData.currentNCellIndex + 1;
                        console.log(`%c切换到同章节下一个视频: ${nextNIndex + 1}/${nCells.length}`, "color:#FF9800");
                        this.playCurrentIndex(nCells.get(nextNIndex));
                    } else {
                        const nextIndex = this._cellData.currentCellIndex + 1;
                        if (nextIndex >= cells.length) {
                            console.log("%c=====================================", "color:#4CAF50;font-size:16px");
                            console.log("%c==============本课程学习完成了==============", "color:#4CAF50;font-size:16px;font-weight:bold");
                            console.log("%c=====================================", "color:#4CAF50;font-size:16px");
                            this._nextUnitPending = false;
                            return;
                        }
                        console.log(`%c切换到下一个章节: ${nextIndex + 1}/${cells.length}`, "color:#FF9800");
                        this._cellData.currentCellIndex = nextIndex;
                        this._cellData.currentNCellIndex = 0;
                        this.playCurrentIndex();
                    }
                } catch (error) {
                    this._nextUnitPending = false;
                    console.error('切换下一小节失败:', error);
                }
            },
            _clearCheckInterval() {
                if (this._checkInterval) {
                    clearInterval(this._checkInterval);
                    this._checkInterval = null;
                }
            },
            _startVideoMonitoring() {
                this._clearCheckInterval();
                this._guardLastTime = 0;
                this._guardLastWallTs = 0;
                this._guardLastResumeTs = 0;
                this._checkInterval = setInterval(() => {
                    this._safe('状态巡检', () => this._checkVideoStatus());
                }, this.configs.videoCheckInterval);
            },
            _tryResumePlayback(reason) {
                const now = Date.now();
                if (now - this._guardLastResumeTs < this.configs.guardResumeCooldownMs) {
                    return;
                }
                this._guardLastResumeTs = now;

                const video = this._getVideoEl();
                if (!video || !this._isPlaying) return;

                console.log(`%c触发视频保活恢复(${reason})`, "color:#607D8B");
                video.play().catch((e) => {
                    console.warn("直接恢复播放失败，尝试静音恢复:", e);
                    video.muted = true;
                    video.play().catch((err) => {
                        console.error("静音恢复播放失败:", err);
                    });
                });
            },
            _checkVideoStatus() {
                try {
                    const video = this._getVideoEl();
                    if (!video) return;

                    if (video.paused && this._isPlaying) {
                        console.log("%c检测到视频暂停，尝试恢复播放...", "color:#FF5722");
                        this._tryResumePlayback("paused");
                    } else if (this._isPlaying && !video.ended) {
                        const now = Date.now();
                        const current = Number(video.currentTime || 0);
                        if (this._guardLastWallTs === 0) {
                            this._guardLastWallTs = now;
                            this._guardLastTime = current;
                        } else {
                            const stalled = Math.abs(current - this._guardLastTime) < 0.01;
                            const stalledMs = now - this._guardLastWallTs;
                            if (stalled && stalledMs >= this.configs.guardNoProgressMs) {
                                this._tryResumePlayback("no-progress");
                                this._guardLastWallTs = now;
                                this._guardLastTime = Number(video.currentTime || 0);
                            } else if (!stalled) {
                                this._guardLastWallTs = now;
                                this._guardLastTime = current;
                            }
                        }
                    }

                    if (video.ended && this._isPlaying) {
                        /*
                         * 防重复跳转：刚跳转完还没出现新视频时，旧 video 依然是 ended，
                         * 监控会再次触发 nextSection —— 这就是"跳回上一节/乱跳"的根源。
                         * 这里用 _awaitingNewVideo 标记挡住。
                         */
                        if (this._awaitingNewVideo) {
                            console.log('%c视频已结束，但正在等待新视频加载（跳过重复触发）', 'color:#8b949e');
                            return;
                        }
                        console.log("%c检测到视频结束，准备切换下一个...", "color:#9C27B0");
                        this._isPlaying = false;
                        this._awaitingNewVideo = true;
                        // 原脚本这里是 nextUnit()，改为优先走「下一节」按钮（失败会自动退回 nextUnit）
                        setTimeout(() => this._safe('自动下一节触发', () => this.nextSection('视频结束')), this.configs.nextSectionDelayMs);
                    }
                } catch (e) {
                    console.error("视频状态检查失败:", e);
                }
            },
            _tryTimes: 0,
            _stepAdvanceTimes: 0,
            _stepSwitchAt: 0,
            _stepSwitchPending: false,
            _delayedNextUnitTimer: null,
            _guardLastTime: 0,
            _guardLastWallTs: 0,
            _guardLastResumeTs: 0,
            async play() {
                if (this._destroyed) return;
                try {
                    const el = this._getVideoEl();
                    /*
                     * 刚跳转完、_getVideoEl() 可能还会返回**旧的、已播完的** video。
                     * 这时候如果 play() 它，就会从 0 重播旧视频 —— "原地跳跃"的直接原因。
                     * 判定方式见 _shouldWaitForNewVideo：按**视频身份**比较，且有硬超时，
                     * 不会像之前的布尔标记那样永久卡死。
                     */
                    if (el && this._staleVideoKey && this._shouldWaitForNewVideo(el)) {
                        return;
                    }
                    if (el == null) {
                        if (this._currentStepTitle() === '视频') {
                            throw new Error('视频组件尚未加载完成');
                        }
                        if (this._advanceLearningStep()) {
                            console.log("%c当前不在视频页，已尝试切到下一学习步骤，2秒后重试", "color:#607D8B");
                            setTimeout(() => this._safe('步骤切换后重试播放', () => this.play()), 2000);
                            return;
                        }
                        /*
                         * 章节测验步骤：测验页有平台反调试（一开 DevTools 就反复断住），
                         * 所以默认**不进入测验**，直接点侧边栏的下一节节点跳过去。
                         */
                        if (this._isOnChapterTestStep()) {
                            if (this.configs.skipChapterTest) {
                                console.log('%c检测到章节测验步骤 → 按配置跳过，直接跳下一节（避免触发测验页反调试）',
                                    'color:#FF9800;font-weight:bold');
                                this._isPlaying = false;
                                this._clearCheckInterval();
                                this.nextSection('跳过章节测验');
                                return;
                            }
                            this._advanceChapterTest();
                            return;
                        }
                        this._isPlaying = false;
                        this._clearCheckInterval();
                        if (this.configs.autoAdvanceNoVideo) {
                            console.warn('%c当前小节未发现视频，按配置切换到下一小节', 'color:#FF9800');
                            this.nextSection('无视频步骤');
                        } else {
                            console.warn('%c当前小节未发现视频或可识别的学习步骤，已安全停止。确认无需完成课件后，可执行 app.nextSection() 或 app.nextUnit()。', 'color:#FF9800');
                        }
                        return;
                    }

                    this._isPlaying = true;
                    this._videoEventHandle();
                    el.playbackRate = this.configs.playbackRate;

                    try {
                        await el.play();
                        this._tryTimes = 0;
                        console.log(`%c视频开始播放，倍速: ${el.playbackRate}x`, "color:#4CAF50");
                        this._startVideoMonitoring();
                    } catch (playError) {
                        console.error("视频播放失败:", playError);
                        this._handlePlayError(playError);
                    }
                } catch (e) {
                    if (this._tryTimes >= this.configs.maxRetries) {
                        console.error("%c视频播放失败，已达到最大重试次数", "color:#F44336;font-weight:bold", e);
                        this._clearCheckInterval();
                        return;
                    }
                    this._tryTimes++;
                    console.log(`%c播放失败，${this.configs.retryInterval / 1000}秒后重试 (${this._tryTimes}/${this.configs.maxRetries})`, "color:#FF9800");
                    setTimeout(() => this._safe('播放失败重试', () => this.play()), this.configs.retryInterval);
                }
            },
            _advanceLearningStep() {
                if (this._stepSwitchPending) {
                    // 超时复位：否则一旦页签点击没成功，这里会永久返回 true，play() 再也走不到后面的分支
                    if (Date.now() - this._stepSwitchAt < 4000) {
                        return true;
                    }
                    this._stepSwitchPending = false;
                }

                const prevTitle = document.getElementsByClassName("prev_title")[0];
                const currentStepTitle = prevTitle ? (prevTitle.title || prevTitle.textContent || "").trim() : "";

                if (currentStepTitle === "章节测验" || currentStepTitle === "视频") {
                    return false;
                }

                const clickElement = (el, label) => {
                    if (!el) return false;
                    this._stepSwitchPending = true;
                    this._stepSwitchAt = Date.now();
                    console.log(`%c尝试点击${label}`, "color:#2196F3");
                    el.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true, view: window }));
                    return true;
                };

                const videoTab = $(".prev_white:visible").filter((_, el) => {
                    const text = ($(el).text() || "").replace(/\s+/g, "");
                    return text === "2视频" || text === "视频";
                }).get(0);
                if (clickElement(videoTab, "“视频”页签")) {
                    return true;
                }

                return false;
            },
            _currentStepTitle() {
                const prevTitle = document.getElementsByClassName('prev_title')[0];
                return prevTitle ? (prevTitle.title || prevTitle.textContent || '').trim() : '';
            },
            _isChapterTest() {
                return this._currentStepTitle() === '章节测验';
            },
            _advanceChapterTest() {
                if (this._chapterAdvanceTimes >= 3) {
                    console.error('%c章节测验页面连续跳转失败，已停止以避免页面循环。请手动处理后执行 app.run()。', 'color:#F44336;font-weight:bold');
                    return;
                }

                // 用同一套"可见按钮"查找逻辑（原脚本写死 #prevNextFocusNext/#right1/.nextChapter，
                // 实测这些常常是隐藏的，真正可见的是 #right2）
                let nextButton = this._findNextSectionButton();
                if (!nextButton) {
                    nextButton = $('#prevNextFocusNext:visible, #right1:visible, .nextChapter:visible').first().get(0);
                }
                if (!nextButton) {
                    console.warn('%c未找到章节测验的下一步按钮，已停止。', 'color:#FF9800');
                    return;
                }

                this._chapterAdvanceTimes++;
                console.log('%c检测到章节测验，尝试进入下一学习步骤', 'color:#607D8B');
                nextButton.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window }));
                setTimeout(() => this._safe('测验后重试播放', () => this.play()), 2000);
            },
            _bindStepNavigation() {
                if (this._stepNavigationBound) {
                    return;
                }
                this._stepNavigationBound = true;

                const reenterVideoMode = () => {
                    this._videoEl = null;
                    this._isPlaying = false;
                    this._stepSwitchPending = true;
                    this._stepSwitchAt = Date.now();
                    setTimeout(() => this._safe('页签切换后接管视频', () => {
                        this._initCellData();
                        this.play();
                    }), 1800);
                };

                $(document).off('click.xuexitongPlayerV3', '.prev_white').on('click.xuexitongPlayerV3', '.prev_white', (e) => {
                    this._safe('页签点击处理', () => {
                        const text = ($(e.currentTarget).text() || "").replace(/\s+/g, "");
                        if (text.includes("视频")) {
                            console.log(`%c检测到步骤切换点击：${text}，准备重新接管视频页`, "color:#607D8B");
                            reenterVideoMode();
                        }
                    });
                });
            },
            _handlePlayError(error) {
                console.error("播放错误详情:", error);
                const video = this._getVideoEl();
                if (video) {
                    video.muted = true;
                    video.play().then(() => {
                        console.log("%c静音播放成功", "color:#4CAF50");
                        this._tryTimes = 0;
                        this._startVideoMonitoring();
                        if (this._delayedNextUnitTimer) {
                            clearTimeout(this._delayedNextUnitTimer);
                            this._delayedNextUnitTimer = null;
                        }
                    }).catch(e => {
                        console.error("静音播放也失败:", e);
                        if (this._delayedNextUnitTimer) {
                            clearTimeout(this._delayedNextUnitTimer);
                        }
                        this._isPlaying = false;
                        if (this._tryTimes >= this.configs.maxRetries) {
                            console.error('%c静音播放失败，已达到最大重试次数', 'color:#F44336;font-weight:bold', e);
                            return;
                        }
                        this._tryTimes++;
                        this._delayedNextUnitTimer = setTimeout(() => this._safe('静音失败后重试', () => {
                            this._delayedNextUnitTimer = null;
                            this.play();
                        }), this.configs.retryInterval);
                    });
                }
            },
            playCurrentIndex(nCell) {
                this._nextUnitPending = false;
                const el = this._getTreeContainer();
                if (!el) {
                    console.warn('%c当前页面没有课程目录，跳过"点目录节点切换"', 'color:#FF9800');
                    return;
                }
                if (!nCell) {
                    const cells = el.children("ul").children("li");
                    const nCells = $(cells.get(this._cellData.currentCellIndex)).find('.posCatalog_select:not(.firstLayer)');
                    nCell = nCells.get(this._cellData.currentNCellIndex);
                }

                const $nCell = $(nCell);
                const clickableSpan = $nCell.find(".posCatalog_name")[0];
                if (!clickableSpan) {
                    console.error("%c===========找不到可点击的课程节点，播放下一个视频失败==============", "color:#F44336");
                    return;
                }

                console.log(`%c点击切换到: ${$(clickableSpan).attr('title') || '未知标题'}`, "color:#2196F3");
                $(clickableSpan).click();
                this._videoEl = null;
                this._isPlaying = false;

                console.log("%c等待视频加载...", "color:#FF9800");
                setTimeout(() => this._safe('目录切换后的接管', () => {
                    this._initCellData();
                    if (this.configs.autoplay) {
                        this.play();
                    }
                }), 3000);
            },
            _initCellData() {
                const el = this._getTreeContainer();
                if (!el) {
                    // 章节测验等步骤没有课程目录，这里直接跳过（不抛异常）
                    console.log('%c当前页面没有课程目录（可能在章节测验/其它步骤），跳过节点统计', 'color:#607D8B');
                    return;
                }
                const cells = el.children("ul").children("li");
                this._cellData.cells = cells.length;
                let nCellCounts = 0;
                let foundCurrent = false;

                cells.each((i, v) => {
                    const nCells = $(v).find('.posCatalog_select:not(.firstLayer)');
                    nCellCounts += nCells.length;
                    nCells.each((j, e) => {
                        const _el = $(e);
                        if (_el.hasClass("posCatalog_active")) {
                            this._cellData.currentCellIndex = i;
                            this._cellData.currentNCellIndex = j;
                            foundCurrent = true;
                            const titleSpan = _el.find('.posCatalog_name')[0];
                            if (titleSpan) {
                                this._cellData.currentVideoTitle = $(titleSpan).attr('title');
                            }
                        }
                    });
                });

                this._cellData.nCells = nCellCounts;

                if (!foundCurrent && nCellCounts > 0) {
                    console.warn("%c未找到当前激活的视频节点，可能需要手动选择", "color:#FF9800");
                }

                // 这门课是 .cells > .ncells 结构时，旧解析器统计为 0 章 0 节，属正常现象。
                // 只在真的解析到东西时才打印，避免每次跳转都刷一行 "0章 0节" 误导人。
                if (this._cellData.cells > 0 || this._cellData.nCells > 0) {
                    console.log(`%c课程信息: ${this._cellData.cells}章, ${this._cellData.nCells}节, 当前: 第${this._cellData.currentCellIndex + 1}章第${this._cellData.currentNCellIndex + 1}节`, "color:#607D8B");
                }
            },
            /*
             * 取目录容器。**注意：找不到时返回 null，不再抛异常。**
             * 原脚本这里是 throw new Error("找不到视频列表")，而进入章节测验等步骤时
             * #coursetree 可能不存在，异常从定时器里逃逸就会被 DevTools 断住。
             */
            _getTreeContainer() {
                if (!this._treeContainerEl) {
                    const el = $('#coursetree');
                    if (el.length <= 0) return null;
                    this._treeContainerEl = el;
                }
                return this._treeContainerEl;
            },
            _hasTree() {
                return !!this._getTreeContainer();
            },
            _getVideoEl() {
                /*
                 * 缓存必须校验"元素还在文档里"。
                 * 页面重载播放器时旧 video 会被移除，但缓存仍指向它、它的 readyState 仍是 4，
                 * 于是判不出"正在加载"，还会一直把已结束的旧视频当成当前视频
                 * （表现为反复尝试推进/原地跳）。
                 */
                if (this._videoEl && !this._videoEl.isConnected) {
                    this._videoEl = null;
                    this._eventVideoEl = null;
                }
                if (!this._videoEl) {
                    try {
                        const findVideo = (frame, depth) => {
                            if (depth > 2) return null;
                            const frameDocument = frame.contentDocument || frame.contentWindow?.document;
                            if (!frameDocument) return null;
                            const $frameDocument = $(frameDocument);
                            const directVideo = $frameDocument.find('video#video_html5_api, video[id*="video_html5"]').get(0);
                            if (directVideo) return directVideo;

                            const nestedFrames = $frameDocument.find('iframe.ans-insertvideo-online, iframe[src*="video"]');
                            for (const nestedFrame of nestedFrames.toArray()) {
                                const nestedVideo = findVideo(nestedFrame, depth + 1);
                                if (nestedVideo) return nestedVideo;
                            }
                            return null;
                        };

                        for (const frame of $('iframe').toArray()) {
                            const video = findVideo(frame, 0);
                            if (video) {
                                this._videoEl = video;
                                break;
                            }
                        }
                    } catch (e) {
                        console.error("获取视频元素失败:", e);
                        return null;
                    }
                }
                if (!this._videoEl) return null;
                return this._videoEl;
            },
            _videoEventHandle() {
                const el = this._videoEl;
                if (!el) {
                    console.log("videoEl未加载");
                    return;
                }

                if (this._eventVideoEl === el) return;
                this._detachVideoEvents();
                this._eventVideoEl = el;
                // 每个事件回调都包一层：任何异常都不许逃逸（逃逸会被 DevTools 断住）
                const wrap = (label, fn) => (ev) => this._safe(label, () => fn.call(this, ev));
                this._boundVideoHandlers = {
                    ended: wrap('视频结束事件', this._handleVideoEnded),
                    loadedmetadata: wrap('视频加载事件', this._handleVideoLoaded),
                    play: wrap('视频播放事件', this._handleVideoPlay),
                    pause: wrap('视频暂停事件', this._handleVideoPause),
                };

                el.addEventListener('ended', this._boundVideoHandlers.ended);
                el.addEventListener('loadedmetadata', this._boundVideoHandlers.loadedmetadata);
                el.addEventListener('play', this._boundVideoHandlers.play);
                el.addEventListener('pause', this._boundVideoHandlers.pause);
            },
            _detachVideoEvents() {
                if (!this._eventVideoEl || !this._boundVideoHandlers) return;
                this._eventVideoEl.removeEventListener('ended', this._boundVideoHandlers.ended);
                this._eventVideoEl.removeEventListener('loadedmetadata', this._boundVideoHandlers.loadedmetadata);
                this._eventVideoEl.removeEventListener('play', this._boundVideoHandlers.play);
                this._eventVideoEl.removeEventListener('pause', this._boundVideoHandlers.pause);
                this._eventVideoEl = null;
                this._boundVideoHandlers = null;
            },
            _handleVideoEnded(e) {
                const title = this._cellData.currentVideoTitle;
                console.warn(`%c============'${title}' 播放完成=============`, "color:#4CAF50;font-weight:bold");
                if (this._awaitingNewVideo || this._nextSectionPending) {
                    console.log('%c播放完成事件重复触发（已在跳转中），忽略', 'color:#8b949e');
                    return;
                }
                this._isPlaying = false;
                this._awaitingNewVideo = true;
                this._clearCheckInterval();
                // 原脚本这里是 nextUnit()，改为优先走侧边栏/「下一节」按钮
                setTimeout(() => this._safe('自动下一节触发', () => this.nextSection('视频结束')), this.configs.nextSectionDelayMs);
            },
            _handleVideoLoaded(e) {
                console.log(`%c============视频加载完成=============`, "color:#2196F3");
                if (this.configs.autoplay && !this._isPlaying) {
                    this.play();
                }
            },
            _handleVideoPlay(e) {
                const title = this._cellData.currentVideoTitle;
                console.info(`%c============'${title}' 开始播放=============`, "color:#4CAF50");
                this._isPlaying = true;
                // 有视频真的开始播了 → 说明"等待新视频"结束、上一轮跳转成功
                this._awaitingNewVideo = false;
                this._staleVideoKey = null;
                this._staleLogged = false;
                this._nextSectionFailures = 0;
                this._stepSwitchPending = false;
                const video = this._getVideoEl();
                this._guardLastTime = Number(video?.currentTime || 0);
                this._guardLastWallTs = Date.now();
                if (this._delayedNextUnitTimer) {
                    clearTimeout(this._delayedNextUnitTimer);
                    this._delayedNextUnitTimer = null;
                }
            },
            _handleVideoPause(e) {
                console.log(`%c============视频暂停=============`, "color:#FF9800");
            },
            _bindPageGuards() {
                const preventPause = (e) => {
                    e.stopPropagation();
                    e.preventDefault();
                };
                const resumePlaybackNow = () => this._tryResumePlayback('page-event');
                this._pageGuards = { preventPause, resumePlaybackNow };
                document.addEventListener('mouseleave', preventPause);
                window.addEventListener('mouseleave', preventPause);
                document.addEventListener('mouseout', preventPause);
                window.addEventListener('mouseout', preventPause);
                window.addEventListener('blur', resumePlaybackNow);
                document.addEventListener('visibilitychange', resumePlaybackNow);
            },
            destroy() {
                this._destroyed = true;
                this._isPlaying = false;
                this._clearCheckInterval();
                this._detachVideoEvents();
                if (this._delayedNextUnitTimer) clearTimeout(this._delayedNextUnitTimer);
                // ===== 新增：清掉自动下一节 / 看门狗的定时器 =====
                if (this._nextSectionTimer) {
                    clearTimeout(this._nextSectionTimer);
                    this._nextSectionTimer = null;
                }
                if (this._watchdogTimer) {
                    clearInterval(this._watchdogTimer);
                    this._watchdogTimer = null;
                }
                this._nextSectionPending = false;
                $(document).off('.xuexitongPlayerV3');
                if (this._pageGuards) {
                    const { preventPause, resumePlaybackNow } = this._pageGuards;
                    document.removeEventListener('mouseleave', preventPause);
                    window.removeEventListener('mouseleave', preventPause);
                    document.removeEventListener('mouseout', preventPause);
                    window.removeEventListener('mouseout', preventPause);
                    window.removeEventListener('blur', resumePlaybackNow);
                    document.removeEventListener('visibilitychange', resumePlaybackNow);
                    this._pageGuards = null;
                }
            },
        };

        window.app = app;
        window[APP_KEY] = app;

        // 排查用：app.envInfo() 打印运行环境，app.version 为脚本版本
        app.version = SCRIPT_VERSION;
        app.envInfo = envInfo;

        try {
            app.run();
            app._bindPageGuards();
        } catch (error) {
            console.error("%c脚本运行失败: ", "color:#F44336;font-weight:bold", error.message);
            console.log("请检查是否在正确的课程播放页面，或者页面结构是否再次发生改变。");
        }
    }
})();

/* ============================================================================
 * v3.7.0-safe 安全兼容补丁（运行时覆盖 app 的方法，不修改上面的原有逻辑）
 * ----------------------------------------------------------------------------
 * 为什么加这个补丁：
 *   原 v3.6.0 在“安全路”（点右侧目录的下一个教学点）失败时，会退而点页面上
 *   可见的 #right2「下一节」按钮（onclick = PCount.next(...)）。这个按钮走的是
 *   平台的“下一步/下一任务点”，而「章节测验」本身也是一个任务点，于是视频播完
 *   点它就会进测验页；进测验页后原脚本的测验识别只认旧版 DOM，失败计数又会
 *   永久锁死，最后表现为“触发防御卡住”。
 *
 * 本补丁的策略（保守优先，宁可停住也不进测验）：
 *   1. 默认禁用「下一节」按钮类兜底：找不到目录节点时只提示、不点击。
 *   2. 一旦检测到自己已经在章节测验页（无论谁点进去的）：立刻点回「知识学习」
 *      页签，或点回当前教学点，绝不继续点下一步。
 *   3. 目录节点按标题过滤“测验/考试/作业/讨论/直播/问卷/公告”，即使目录里混了
 *      测验节点也不会点。
 *   4. 前进核对增加 chapterId 判据；同一小节 15 秒内不重复点击，避免触发平台防御。
 *   5. 失败计数不再永久锁死：到达上限后冷却 60 秒自动复位。
 *   6. 目录定位兼容：顶层 #coursetree → 同源 iframe 里的 #coursetree → 文档内
 *      div.ncells/.posCatalog_select → getTeacherAjax 链接；节点列表变化时重新定位，
 *      避免用旧下标点错节点。
 *   7. 视频扫描放宽到页面内任意 <video>（含两层 iframe），减少“找不到播放器”。
 *   8. 目录高亮最多重试 60 秒（慢机器高亮后到也能记住位置）。
 *
 * 安装：本文件 = 原 v3.6.0 + 本补丁，整体覆盖原脚本即可（不需要装第二个脚本）。
 * 排查：页面控制台执行 app.safeDiagnose()。
 * 想恢复旧行为（允许点「下一节」按钮，会进测验，风险自负）：
 *   控制台执行 app.safeConfig.allowUnsafeNextButton = true;
 * ========================================================================== */
(function () {
    'use strict';

    var VERSION = '3.7.0-safe';
    var APP_KEY = '__xuexitongPlayerV3';
    var PATCH_FLAG = '__safePatchV37';
    var BADGE_ID = '__xuexitong_badge';

    var CONFIG = {
        allowUnsafeNextButton: false,      // true = 恢复旧行为（会点“下一节”按钮，可能进测验）
        quizEscapeCooldownMs: 8000,        // 两次“退回学习页”的最小间隔
        quizEscapeMaxAttempts: 8,          // 10 分钟内最多尝试几次退回，超过就只提示
        blockedWarnIntervalMs: 20000,      // “已停止自动跳转”提示的节流
        sameChapterClickCooldownMs: 15000, // 同一 chapterId 两次自动点击的最小间隔
        latchResetIntervalMs: 60000,       // 失败计数到达上限后的自动解锁冷却
        treeRetryMs: 2000,                 // 目录高亮识别重试间隔
        treeRetryMax: 30                   // 最多重试次数（30 × 2s = 60s）
    };

    try {
        var userCfg = window.__XUEXITONG_SAFE_CONFIG;
        if (userCfg && typeof userCfg === 'object') {
            for (var cfgKey in userCfg) {
                if (Object.prototype.hasOwnProperty.call(userCfg, cfgKey)) CONFIG[cfgKey] = userCfg[cfgKey];
            }
        }
    } catch (e0) { /* ignore */ }

    /* ======================= 基础工具 ======================= */

    function log() {
        try {
            var a = ['%c[安全模式]', 'color:#2196F3;font-weight:bold'].concat(Array.prototype.slice.call(arguments));
            console.log.apply(console, a);
        } catch (e) { /* ignore */ }
    }

    function warn() {
        try {
            var a = ['%c[安全模式]', 'color:#FF9800;font-weight:bold'].concat(Array.prototype.slice.call(arguments));
            console.warn.apply(console, a);
        } catch (e) { /* ignore */ }
    }

    function nowMs() {
        return (typeof Date.now === 'function') ? Date.now() : new Date().getTime();
    }

    function clean(s) {
        return String(s == null ? '' : s).replace(/[\s\u00a0]+/g, '');
    }

    function chapterId() {
        try {
            var m = String(location.href).match(/[?&](?:chapterId|chapterid)=(\d+)/);
            return m ? m[1] : '';
        } catch (e) {
            return '';
        }
    }

    function isVisible(el) {
        if (!el) return false;
        try { if (el.getClientRects && el.getClientRects().length > 0) return true; } catch (e) { /* ignore */ }
        try { return el.offsetWidth > 0 || el.offsetHeight > 0; } catch (e) { return false; }
    }

    function ownText(el) {
        var t = '';
        try {
            for (var n = el.firstChild; n; n = n.nextSibling) {
                if (n.nodeType === 3) t += (n.nodeValue || '');
            }
        } catch (e) { /* ignore */ }
        return clean(t);
    }

    function q(sel, ctx) {
        try { return (ctx || document).querySelector(sel); } catch (e) { return null; }
    }

    function qa(sel, ctx) {
        try { return (ctx || document).querySelectorAll(sel); } catch (e) { return []; }
    }

    function clickEl(el, label) {
        if (!el) return false;
        var win = window;
        try { win = (el.ownerDocument && el.ownerDocument.defaultView) || window; } catch (e) { /* ignore */ }
        try {
            var ev = null;
            try {
                if (typeof MouseEvent === 'function') {
                    ev = new MouseEvent('click', { bubbles: true, cancelable: true, view: win });
                }
            } catch (e1) { ev = null; }
            if (!ev && win.document && win.document.createEvent) {
                ev = win.document.createEvent('MouseEvents');
                ev.initEvent('click', true, true);
            }
            if (ev) el.dispatchEvent(ev);
            else if (el.click) el.click();
            log('已点击：' + (label || ((el.tagName || '?').toLowerCase())));
            return true;
        } catch (e2) {
            try {
                if (el.click) { el.click(); log('已点击（click 兜底）：' + (label || '')); return true; }
            } catch (e3) { /* ignore */ }
            return false;
        }
    }

    function setSafeBadge(text, color) {
        try {
            if (!document.body) return;
            var el = document.getElementById(BADGE_ID);
            if (!el) {
                el = document.createElement('div');
                el.id = BADGE_ID;
                document.body.appendChild(el);
            }
            el.textContent = text;
            el.title = '安全模式状态（页面控制台执行 app.safeDiagnose() 可看判定依据）';
            el.style.cssText = [
                'position:fixed', 'left:8px', 'bottom:8px', 'z-index:2147483000',
                'padding:4px 9px', 'border-radius:5px', 'color:#fff',
                'background:' + color, 'opacity:.9', 'cursor:pointer',
                'font:12px/1.5 system-ui,-apple-system,"Microsoft YaHei",sans-serif',
                'box-shadow:0 2px 6px rgba(0,0,0,.25)', 'user-select:none'
            ].join(';');
        } catch (e) { /* ignore */ }
    }

    /* ======================= 页面类型识别 ======================= */

    function activeTabTexts() {
        var out = [];
        try {
            var els = qa('.on, .active, .current, .currents, .selected, [aria-selected="true"]');
            for (var i = 0; i < els.length; i++) {
                var el = els[i];
                if (!el || el.id === BADGE_ID) continue;
                var t = clean(el.textContent);
                if (t && t.length <= 12 && isVisible(el)) out.push(t);
            }
        } catch (e) { /* ignore */ }
        return out;
    }

    /*
     * 章节测验页证据（分数 >= 2 判定为测验页）。
     * 只认“强特征”，避免把视频页/文档页误判成测验页。
     */
    function quizEvidence() {
        var ev = { score: 0, why: [] };
        try {
            if (q('#questionList, .questionList, #questionListWrap, .question-list, #questionWrap, .questionWrap')) {
                ev.score += 2; ev.why.push('题目列表容器'); return ev;
            }
            var qs = qa('.TiMu, .questionLi, .question-item, .mark_item, .q-title');
            if (qs.length) {
                ev.score += 2; ev.why.push('题目元素x' + qs.length); return ev;
            }
            var tabs = activeTabTexts();
            for (var i = 0; i < tabs.length; i++) {
                if (/章节测验|测验|考试/.test(tabs[i])) {
                    ev.score += 2; ev.why.push('激活页签:' + tabs[i]); return ev;
                }
            }
            var oldTitle = '';
            try {
                var pt = document.getElementsByClassName('prev_title')[0];
                if (pt) oldTitle = clean(pt.title || pt.textContent || '');
            } catch (e) { /* ignore */ }
            if (/章节测验|章节检测|测验|考试/.test(oldTitle)) {
                ev.score += 2; ev.why.push('prev_title:' + oldTitle); return ev;
            }
            if (q('#submitBtn, .submitBtn, .btnSubmit, #submit, .completeBtn, .submit-btn')) {
                ev.score += 1; ev.why.push('提交按钮');
            }
            var bodyText = '';
            try {
                bodyText = String((document.body && (document.body.innerText || document.body.textContent)) || '').slice(0, 30000);
            } catch (e) { bodyText = ''; }
            if (/暂时保存/.test(bodyText)) { ev.score += 1; ev.why.push('暂时保存'); }
            if (/提交/.test(bodyText) && /单选题|多选题|判断题|填空题/.test(bodyText)) {
                ev.score += 2; ev.why.push('提交+题型');
            }
        } catch (e) {
            ev.why.push('检测异常');
        }
        return ev;
    }

    function detectQuiz(app) {
        var t = nowMs();
        if (app.__safeQuizAt && (t - app.__safeQuizAt) < 400) return app.__safeQuizVal;
        var ev = quizEvidence();
        var val = ev.score >= 2;
        app.__safeQuizAt = t;
        app.__safeQuizVal = val;
        app.__safeQuizWhy = ev.why;
        return val;
    }

    /* ======================= 目录 / 视频定位 ======================= */

    function treeRootOf(app) {
        var cached = app.__safeTreeRoot;
        if (cached) {
            try {
                if (cached.isConnected !== false && cached.ownerDocument && cached.ownerDocument.documentElement) return cached;
            } catch (e) { /* ignore */ }
            app.__safeTreeRoot = null;
        }
        var r = null;
        try { r = document.getElementById('coursetree'); } catch (e) { r = null; }
        if (r) { app.__safeTreeRoot = r; return r; }
        var frames = qa('iframe');
        for (var i = 0; i < frames.length; i++) {
            var d = null;
            try { d = frames[i].contentDocument; } catch (e) { d = null; }
            if (!d) continue;
            try { r = d.getElementById ? d.getElementById('coursetree') : null; } catch (e) { r = null; }
            if (r) {
                app.__safeTreeRoot = r;
                log('课程目录位于同源 iframe 内，已启用跨 frame 目录支持');
                return r;
            }
        }
        return null;
    }

    function listSig(nodes) {
        if (!nodes || !nodes.length) return '';
        return nodes.length + '|' + String(nodes[0].title || '') + '|' + String(nodes[nodes.length - 1].title || '');
    }

    function findAnyVideo() {
        try { var v = document.querySelector('video'); if (v) return v; } catch (e) { /* ignore */ }
        var frames = qa('iframe');
        for (var i = 0; i < frames.length; i++) {
            var d = null;
            try { d = frames[i].contentDocument; } catch (e) { d = null; }
            if (!d) continue;
            try { var v2 = d.querySelector('video'); if (v2) return v2; } catch (e) { /* ignore */ }
            var inner = [];
            try { inner = d.querySelectorAll('iframe'); } catch (e) { inner = []; }
            for (var j = 0; j < inner.length; j++) {
                var d2 = null;
                try { d2 = inner[j].contentDocument; } catch (e) { d2 = null; }
                if (!d2) continue;
                try { var v3 = d2.querySelector('video'); if (v3) return v3; } catch (e) { /* ignore */ }
            }
        }
        return null;
    }

    /* 从给定的行集合构建“教学点节点”列表（结构判断逻辑与原脚本一致） */
    function nodeListFrom($, $rows, app) {
        var els = $rows.toArray();
        var nodes = [];
        for (var i = 0; i < els.length; i++) {
            var el = els[i];
            if (!el) continue;
            try { if (el.id === BADGE_ID) continue; } catch (e) { /* ignore */ }
            var $el = $(el);
            var isContainer = false;
            for (var j = 0; j < els.length; j++) {
                if (j !== i && els[j] !== el && el.contains && el.contains(els[j])) { isContainer = true; break; }
            }
            if (isContainer) continue;

            var $explicit = $el.find('[onclick*="getTeacherAjax"]').filter(function () {
                var st = String($(this).attr('style') || '');
                return /cursor\s*:\s*pointer/i.test(st) || !$(this).find('a').length;
            }).first();

            var clickCandidates = [];
            var pairs = [
                [$explicit, 'span[onclick=getTeacherAjax]（页面标注的可点元素）'],
                [$el.find('[onclick*="getTeacherAjax"]').first(), '[onclick*=getTeacherAjax]'],
                [$el.find('a').first(), 'a（链接）'],
                [$el.find('h4').first(), 'h4（标题）'],
                [$el.find('.posCatalog_name').first(), '.posCatalog_name'],
                [$el, '整行']
            ];
            for (var p = 0; p < pairs.length; p++) {
                var $c = pairs[p][0];
                if (!$c || !$c.length) continue;
                var dom = $c.get(0);
                var exists = false;
                for (var k = 0; k < clickCandidates.length; k++) {
                    if (clickCandidates[k].el === dom) { exists = true; break; }
                }
                if (!exists) clickCandidates.push({ el: dom, desc: pairs[p][1] });
            }

            var $click = $el.find('a').first();
            if (!$click.length) $click = $el.find('h4').first();
            if (!$click.length) $click = $el.find('.posCatalog_name').first();
            if (!$click.length) $click = $el;

            var title = '';
            var active = false;
            try { title = app._sidebarNodeTitle ? app._sidebarNodeTitle($el) : clean($el.text()); } catch (e) { title = clean($el.text()); }
            try { active = app._isStrongActive ? app._isStrongActive(el) : false; } catch (e) { active = false; }

            nodes.push({
                el: el,
                clickEl: $click.get(0),
                clickCandidates: clickCandidates,
                title: title,
                active: active
            });
        }
        return nodes;
    }

    function findClickableByText(texts, preferSel) {
        var best = null;
        var bestScore = -1;
        var all = qa('a, span, div, li, button, label, em, i');
        for (var i = 0; i < all.length; i++) {
            var el = all[i];
            if (!el || el.id === BADGE_ID) continue;
            var t = ownText(el);
            if (!t) {
                var whole = clean(el.textContent);
                if (whole && whole.length <= 6) t = whole;
            }
            if (!t) continue;
            var hit = false;
            for (var k = 0; k < texts.length; k++) {
                var want = texts[k];
                if (t === want || (t.indexOf(want) === 0 && t.length <= want.length + 3)) { hit = true; break; }
            }
            if (!hit) continue;
            if (!isVisible(el)) continue;
            var score = 1;
            try {
                if (preferSel && el.closest && el.closest(preferSel)) score += 5;
                var tag = (el.tagName || '').toLowerCase();
                if (tag === 'a' || tag === 'button') score += 2;
                if (el.children.length === 0) score += 1;
            } catch (e) { /* ignore */ }
            if (score > bestScore) { bestScore = score; best = el; }
        }
        if (!best) return null;
        try {
            if (best.closest) {
                var clickable = best.closest('a, button');
                if (clickable) return clickable;
            }
        } catch (e) { /* ignore */ }
        return best;
    }

    /* ======================= 安装补丁 ======================= */

    function install(app) {
        if (!app || app[PATCH_FLAG]) return;
        app.safeVersion = VERSION;
        app.safeMode = true;
        app.safeConfig = CONFIG;

        /* 保存原方法，避免递归调用 */
        var orig = {
            nextSection: app.nextSection,
            nextUnit: app.nextUnit,
            clickNextSidebarNode: app._clickNextSidebarNode,
            sidebarNodes: app._sidebarNodes,
            findNextSectionButton: app._findNextSectionButton,
            isOnChapterTestStep: app._isOnChapterTestStep,
            advanceChapterTest: app._advanceChapterTest,
            verifyAdvance: app._verifyAdvance,
            sectionSnapshot: app._sectionSnapshot,
            sectionChanged: app._sectionChanged,
            getVideoEl: app._getVideoEl,
            getTreeContainer: app._getTreeContainer,
            rememberInitial: app._rememberInitialSidebarIndex,
            clickElement: app._clickElement,
            play: app.play,
            destroy: app.destroy
        };
        app.__origGetVideoEl = orig.getVideoEl;

        /* ---------- 1. 测验页识别 ---------- */
        app._isQuizPage = function () {
            return detectQuiz(this);
        };

        /* ---------- 2. 退回学习页 ---------- */
        app._clickKnowledgeTab = function () {
            var el = findClickableByText(['知识学习', '课程学习', '知识学习任务点'],
                '.prev_white, [class*="prev_white"], [class*="prev_title"], .tab, [class*="tab"], [role="tab"], .nav, [class*="nav"]');
            if (!el) {
                el = findClickableByText(['视频', '2视频'],
                    '.prev_white, [class*="prev_white"], .tab, [class*="tab"], [role="tab"]');
            }
            if (!el) return false;
            return clickEl(el, '「知识学习 / 视频」页签');
        };

        app._clickCurrentNode = function () {
            var nodes = [];
            try { nodes = this._sidebarNodes(); } catch (e) { nodes = []; }
            if (!nodes.length) return false;
            var cid = chapterId();
            var pick = null;
            for (var i = 0; i < nodes.length; i++) {
                var n = nodes[i];
                if (n.active) pick = n;
                var el = n.clickEl || n.el;
                var attr = '';
                try {
                    attr = (el && el.getAttribute ? ((el.getAttribute('onclick') || '') + ' ' + (el.getAttribute('href') || '')) : '');
                } catch (e) { attr = ''; }
                if (cid && attr.indexOf(cid) >= 0) { pick = n; break; }
            }
            if (!pick) return false;
            var cands = (pick.clickCandidates && pick.clickCandidates.length)
                ? pick.clickCandidates
                : [{ el: pick.clickEl, desc: 'clickEl' }];
            return this._clickElement(cands[0].el, '当前教学点「' + pick.title + '」（退回学习页）');
        };

        app._escapeQuiz = function (why) {
            if (this._destroyed) return false;
            var t = nowMs();
            if (this.__safeEscAt && (t - this.__safeEscAt) < CONFIG.quizEscapeCooldownMs) return false;
            if (!this.__safeEscFirstAt || (t - this.__safeEscFirstAt) > 600000) {
                this.__safeEscFirstAt = t;
                this.__safeEscCount = 0;
            }
            this.__safeEscCount = (this.__safeEscCount || 0) + 1;
            if (this.__safeEscCount > CONFIG.quizEscapeMaxAttempts) {
                this._safeBlocked('反复检测到章节测验页，已停止自动操作');
                return false;
            }
            this.__safeEscAt = t;
            warn('检测到章节测验（' + (why || '') + '）→ 阻止自动跳转，尝试退回学习页');
            setSafeBadge('安全模式：检测到章节测验，正在退回学习页…', '#F57C00');
            var ok = this._clickKnowledgeTab();
            if (!ok) ok = this._clickCurrentNode();
            this._nextSectionPending = false;
            this._pendingSidebarIndex = null;
            this._awaitingNewVideo = false;
            this._staleVideoKey = null;
            this._isPlaying = false;
            if (ok) {
                var self = this;
                setTimeout(function () {
                    try { self.play(); } catch (e) { /* ignore */ }
                }, 1800);
            } else {
                setSafeBadge('安全模式：当前在章节测验页，已停止自动操作（请手动点「知识学习」）', '#F57C00');
            }
            return ok;
        };

        /* ---------- 3. 停止提示 ---------- */
        app._safeBlocked = function (msg) {
            this.__safeBlockedMsg = msg;
            var t = nowMs();
            if (!this.__safeBlockedAt || (t - this.__safeBlockedAt) > CONFIG.blockedWarnIntervalMs) {
                this.__safeBlockedAt = t;
                warn('已停止自动跳转：' + msg + '（安全模式不会点「下一节」按钮，避免进入章节测验）');
                setSafeBadge('安全模式：' + msg + '｜请手动点下一节', '#F57C00');
            }
        };

        /* ---------- 4. 安全路：侧边栏下一个教学点 ---------- */
        app._nodeLooksUnsafe = function (node) {
            var t = clean(node && node.title || '');
            if (!t) return false;
            if (/章节测验|测验|考试|作业|讨论|直播|问卷|公告/.test(t)) return true;
            return false;
        };

        app._treeRoot = function () {
            return treeRootOf(this);
        };

        app._sidebarNodes = function () {
            if (document.getElementById('coursetree')) {
                var list = orig.sidebarNodes.apply(this, arguments);   // 原结构：优先沿用原逻辑
                if (list && list.length) return list;
            }
            var $ = window.jQuery;
            if (!$ || !$.fn) return [];
            var root = this._treeRoot();
            if (root) {
                var $rows = $(root).find('div.ncells');
                if (!$rows.length) $rows = $(root).find('.posCatalog_select:not(.firstLayer)');
                if ($rows.length) return nodeListFrom($, $rows, this);
            }
            /* 文档范围内兜底：新版页面可能没有 #coursetree，但行结构仍是 .ncells */
            var $any = $(document).find('div.ncells');
            if (!$any.length) $any = $(document).find('.posCatalog_select:not(.firstLayer)');
            if ($any.length) return nodeListFrom($, $any, this);
            /* 最后兜底：getTeacherAjax 链接 */
            var links = qa('[onclick*="getTeacherAjax"], a[href*="getTeacherAjax"]');
            if (!links.length) return [];
            var $rows2 = $();
            for (var i = 0; i < links.length; i++) {
                var row = links[i];
                for (var up = 0; up < 4 && row && row.parentNode; up++) {
                    row = row.parentNode;
                    if (!row || row === document.body || row === document.documentElement) break;
                    var txt = clean(row.textContent);
                    if (txt && txt.length >= 2 && txt.length <= 80) break;
                }
                if (row && row !== document.body && row !== document.documentElement) $rows2 = $rows2.add(row);
            }
            if (!$rows2.length) return [];
            return nodeListFrom($, $rows2, this);
        };

        app._clickNextSidebarNode = function () {
            var nodes = this._sidebarNodes();
            if (!nodes.length) {
                this._safeBlocked('目录里没有可用的教学点节点（可能是新版结构不认识）');
                return false;
            }
            /* 节点列表变了就重新定位，避免拿旧下标点到别的节点 */
            var sig = listSig(nodes);
            if (this.__safeListSig && sig !== this.__safeListSig) {
                this.__safeListSig = sig;
                var redetected = -1;
                try { redetected = this._detectedSidebarIndex(nodes); } catch (e) { redetected = -1; }
                this._sidebarIndex = redetected >= 0 ? redetected : undefined;
                log('目录节点列表发生变化，重新定位：' + (redetected >= 0 ? ('第 ' + (redetected + 1) + ' 个') : '未识别到高亮'));
            } else if (!this.__safeListSig) {
                this.__safeListSig = sig;
            }

            var pos = this._resolveSidebarPosition(nodes);
            if (pos.ahead) {
                var v = this._getVideoEl();
                if (!v) {
                    if (this._isQuizPage()) {
                        this._escapeQuiz('页面已前进但找不到播放器');
                        return false;
                    }
                    /* 文档/图文步骤本来就没有播放器，这是正常情况，直接接管 */
                    this._sidebarIndex = pos.index;
                    log('页面已自行前进到第 ' + (pos.index + 1) + '/' + nodes.length + ' 个教学点（当前步骤无播放器，按文档步骤继续）');
                    return 'already-ahead';
                }
                this._sidebarIndex = pos.index;
                log('页面已自行前进到第 ' + (pos.index + 1) + '/' + nodes.length + ' 个教学点，本轮不点击');
                return 'already-ahead';
            }
            if (pos.index < 0) {
                this._safeBlocked('无法确定当前在第几个教学点（高亮不唯一且无记忆位置）');
                return false;
            }
            this._sidebarIndex = pos.index;
            var target = pos.index + 1;
            var skipped = 0;
            while (target < nodes.length && skipped < 10) {
                if (this._nodeLooksUnsafe(nodes[target])) {
                    log('跳过疑似非视频节点：' + nodes[target].title);
                    target++;
                    skipped++;
                    continue;
                }
                break;
            }
            if (target >= nodes.length) {
                this._safeBlocked('已经到最后一个教学点（或后面全是非视频节点）');
                return false;
            }
            this._pendingSidebarIndex = target;
            this._lastSidebarTarget = target;
            var node = nodes[target];
            var cands = (node.clickCandidates && node.clickCandidates.length)
                ? node.clickCandidates
                : [{ el: node.clickEl, desc: 'clickEl' }];
            var ladder = Math.min(this._clickLadder || 0, cands.length - 1);
            var cand = cands[ladder];
            log('侧边栏第 ' + (target + 1) + '/' + nodes.length + ' 个教学点：' + node.title +
                (ladder > 0 ? '（第 ' + (ladder + 1) + ' 种点击方式）' : ''));
            return this._clickElement(cand.el, '侧边栏教学点「' + node.title + '」（' + cand.desc + '）');
        };

        app._clickElement = function (el, label) {
            if (!el) return false;
            var self = this;
            try {
                self._selfClicking = true;
                try { clickEl(el, label); }
                finally { setTimeout(function () { self._selfClicking = false; }, 0); }
                return true;
            } catch (e) {
                warn('点击失败：' + (e && e.message));
                return false;
            }
        };

        /* ---------- 5. 禁用“下一节”按钮兜底 ---------- */
        app._findNextSectionButton = function () {
            if (!CONFIG.allowUnsafeNextButton) return null;
            if (this._isQuizPage()) return null;
            return orig.findNextSectionButton.apply(this, arguments);
        };

        /* ---------- 6. 测验页识别：接管原脚本的判断 ---------- */
        app._isOnChapterTestStep = function () {
            try { if (this._isQuizPage()) return true; } catch (e) { /* ignore */ }
            try { return orig.isOnChapterTestStep.apply(this, arguments); } catch (e) { return false; }
        };

        app._advanceChapterTest = function () {
            return this._escapeQuiz('原逻辑试图在测验页点“下一步”');
        };

        /* ---------- 7. 核对：落到测验页时不当成“前进成功” ---------- */
        app._sectionSnapshot = function () {
            var s = null;
            try { s = orig.sectionSnapshot.apply(this, arguments); } catch (e) { s = null; }
            try { if (s) s.__safeCid = chapterId(); } catch (e) { /* ignore */ }
            return s;
        };

        app._sectionChanged = function (before) {
            try { if (this._isQuizPage()) return false; } catch (e) { /* ignore */ }
            try {
                var cid = chapterId();
                if (before && before.__safeCid && cid && cid !== before.__safeCid) return true;
            } catch (e) { /* ignore */ }
            return orig.sectionChanged.apply(this, arguments);
        };

        app._verifyAdvance = function (before, ctx) {
            if (this._isQuizPage()) {
                this._nextSectionPending = false;
                this._pendingSidebarIndex = null;
                this._staleVideoKey = null;
                this._escapeQuiz('核对时发现已在测验页');
                return;
            }
            return orig.verifyAdvance.apply(this, arguments);
        };

        /* ---------- 8. 目录高亮重试（慢机器高亮后到） ---------- */
        app._rememberInitialSidebarIndex = function () {
            var self = this;
            var tries = 0;
            var done = false;
            function attempt() {
                if (self._destroyed || done) return;
                var nodes = [];
                try { nodes = self._sidebarNodes(); } catch (e) { nodes = []; }
                if (nodes.length) {
                    var d = -1;
                    try { d = self._detectedSidebarIndex(nodes); } catch (e) { d = -1; }
                    if (d >= 0) {
                        self._sidebarIndex = d;
                        self.__safeListSig = listSig(nodes);
                        done = true;
                        log('初始位置：第 ' + (d + 1) + '/' + nodes.length + ' 个教学点「' + nodes[d].title + '」');
                        return;
                    }
                }
                tries++;
                if (tries >= CONFIG.treeRetryMax) {
                    warn('目录高亮在 ' + Math.round(CONFIG.treeRetryMax * CONFIG.treeRetryMs / 1000) + ' 秒内没就绪，跳转时仍会重新识别');
                    return;
                }
                setTimeout(attempt, CONFIG.treeRetryMs);
            }
            attempt();
        };

        /* ---------- 9. 视频 / 目录缓存兼容 ---------- */
        app._getVideoEl = function () {
            var v = null;
            try { v = orig.getVideoEl.apply(this, arguments); } catch (e) { v = null; }
            if (v) return v;
            var any = findAnyVideo();
            if (any) {
                this._videoEl = any;
                this._eventVideoEl = null;   // 让 _videoEventHandle 重新绑定
                return any;
            }
            return null;
        };

        app._getTreeContainer = function () {
            var el = null;
            try { el = orig.getTreeContainer.apply(this, arguments); } catch (e) { el = null; }
            try {
                if (el && el.length && el[0] && el[0].isConnected === false) {
                    this._treeContainerEl = null;
                    el = orig.getTreeContainer.apply(this, arguments);
                }
            } catch (e) { /* ignore */ }
            return el;
        };

        /* ---------- 10. 失败闩锁：不再永久停摆 ---------- */
        function safeNextSection(reason) {
            var self = app;
            var maxFail = (self.configs && self.configs.maxNextFailures) || 3;
            if (self._nextSectionFailures >= maxFail) {
                var t0 = nowMs();
                if (!self.__safeLatchAt || (t0 - self.__safeLatchAt) > CONFIG.latchResetIntervalMs) {
                    self.__safeLatchAt = t0;
                    self._nextSectionFailures = 0;
                    warn('连续失败达到上限 → 解除锁定，稍后重试（安全模式不会点「下一节」按钮）');
                } else {
                    return false;
                }
            }
            var nodes = [];
            try { nodes = self._sidebarNodes(); } catch (e) { nodes = []; }
            var pos = null;
            if (nodes.length && self._resolveSidebarPosition) {
                try { pos = self._resolveSidebarPosition(nodes); } catch (e) { pos = null; }
            }
            var safe = !!(pos && (pos.ahead || pos.index >= 0));
            if (!safe) {
                try { self._awaitingNewVideo = false; } catch (e) { /* ignore */ }
                self._safeBlocked(nodes.length ? '无法确定当前在第几个教学点' : '没有找到课程目录节点（可能是新版结构不认识）');
                return false;
            }
            var cid = chapterId();
            if (cid && self.__safeClickCid === cid && self.__safeClickCidAt &&
                (nowMs() - self.__safeClickCidAt) < CONFIG.sameChapterClickCooldownMs) {
                log('同一小节 ' + cid + ' 刚点过，忽略重复跳转请求（防止触发平台防御）');
                return false;
            }
            var r = orig.nextSection.apply(self, arguments);
            if (r && cid) {
                self.__safeClickCid = cid;
                self.__safeClickCidAt = nowMs();
            }
            return r;
        }

        app.nextSection = function () {
            if (this._destroyed) return false;
            if (this._isQuizPage()) {
                this._escapeQuiz('触发自动跳转时已经在测验页');
                return false;
            }
            if (this.__safeInNext) return false;
            this.__safeInNext = true;
            try {
                return safeNextSection.apply(this, arguments);
            } finally {
                this.__safeInNext = false;
            }
        };

        app.nextUnit = function () {
            if (this._destroyed) return;
            if (this._isQuizPage()) {
                this._escapeQuiz('nextUnit 时检测到测验页');
                return;
            }
            this._safeBlocked('没有可安全使用的“下一节”入口（安全模式不点按钮）');
        };

        /* ---------- 11. 播放入口：测验页直接退回 ---------- */
        app.play = function () {
            if (this._destroyed) return;
            if (this._isQuizPage()) {
                this._escapeQuiz('play 时检测到测验页');
                return;
            }
            return orig.play.apply(this, arguments);
        };

        /* ---------- 12. destroy 清理 ---------- */
        app.destroy = function () {
            try { if (this.__safePollTimer) { clearInterval(this.__safePollTimer); this.__safePollTimer = null; } } catch (e) { /* ignore */ }
            return orig.destroy.apply(this, arguments);
        };

        /* ---------- 13. 诊断 ---------- */
        app.safeDiagnose = function () {
            var nodes = [];
            var pos = null;
            var ev = null;
            try { nodes = this._sidebarNodes(); } catch (e) { nodes = []; }
            try { if (nodes.length) pos = this._resolveSidebarPosition(nodes); } catch (e) { pos = null; }
            try { ev = quizEvidence(); } catch (e) { ev = null; }
            var lines = [
                '=== 安全模式诊断 ' + VERSION + ' ===',
                '地址: ' + location.href,
                'chapterId: ' + (chapterId() || '(无)'),
                '是否测验页: ' + (this._isQuizPage() ? '是' : '否') +
                    (ev ? '   证据: ' + ev.why.join(' / ') + '   分数: ' + ev.score : ''),
                '目录根: ' + (this._treeRoot ? (this._treeRoot() ? '找到' : '没有') : '未知'),
                '目录节点数: ' + nodes.length,
                '唯一高亮: ' + (pos && pos.detected >= 0 ? (pos.detected + 1) : '无'),
                '记忆位置: ' + (typeof this._sidebarIndex === 'number' ? (this._sidebarIndex + 1) : '无'),
                '上次自动跳转 chapterId: ' + (this.__safeClickCid || '(无)'),
                '连续失败: ' + (this._nextSectionFailures || 0) + ' / ' + ((this.configs && this.configs.maxNextFailures) || 3),
                '安全配置: allowUnsafeNextButton=' + CONFIG.allowUnsafeNextButton +
                    ', sameChapterClickCooldownMs=' + CONFIG.sameChapterClickCooldownMs
            ];
            var text = lines.join('\n');
            console.log(text);
            try {
                if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text);
            } catch (e) { /* ignore */ }
            return text;
        };

        window.__XUEXITONG_SAFE_APP = app;
        app[PATCH_FLAG] = true;   // 全部方法替换完成后再打标记，失败可重试

        setSafeBadge('安全模式已启用（' + VERSION + '）｜不会自动进入章节测验', '#2E7D32');
        log('已安装（' + VERSION + '）。目录节点安全跳转已接管；「下一节」按钮兜底已禁用。');
        log('排查用：app.safeDiagnose()；恢复旧行为：app.safeConfig.allowUnsafeNextButton = true');
    }

    /* ======================= 等待原脚本实例 ======================= */

    var installedApp = null;

    function tryInstall() {
        var app = window[APP_KEY] || window.app;
        if (!app || typeof app.nextSection !== 'function') return;
        if (app[PATCH_FLAG]) { installedApp = app; return; }
        try {
            install(app);
            installedApp = app;
        } catch (e) {
            try { delete app[PATCH_FLAG]; } catch (e2) { /* ignore */ }
            warn('安全模式安装失败：' + (e && e.message));
        }
    }

    tryInstall();
    setInterval(tryInstall, 1000);

    setTimeout(function () {
        if (!installedApp) {
            warn('120 秒内没有等到原脚本实例：原脚本可能没有启动，请看页面左下角角标是否红字。');
        }
    }, 120000);
})();
