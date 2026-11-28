import { useEffect, useRef, useState } from "react";
import { useValue } from "cs2/api";

import { EmptyHint, MiniButton, Section } from "./Controls";
import {
  RegulationListedCompany,
  RegulationPendingListing,
  RegulationSnapshot,
} from "./types";
import { formatDay, formatInteger, formatMoney, formatNumber, formatPercent, toneClass } from "./format";
import {
  approveAllEligible,
  approveListing,
  CAPITAL_ACTION_BUYBACK,
  CAPITAL_ACTION_OFFERING,
  CAPITAL_ACTION_PERCENTS,
  locateCompany,
  mergerBinding,
  rejectListing,
  renameListedCompany,
  requestCapitalAction,
} from "./bindings";

import styles from "./styles.css";

/**
 * ④ 上市审批标签页。
 *
 * 内容映射（契约 §2 listings / §三 触发器）：
 *   ipoOpen / threshold → 顶部状态
 *   pending[]           → 待审批队列（公司名 / 行业 / 规模 / 员工数 / 建议代码 / 建议发行价 / 是否达门槛）
 *                         未达门槛的行**置灰**并给出 reason（用透明度，不用 :disabled 伪类）
 *   listed[]            → 已上市清单（代码 / 名称 / 上市游戏日 / 当前价 / 涨跌幅，涨红跌绿）
 *                         **每行可改名**（契约 §二十四 追加）：点「改名」→ 行内出现文本输入框
 *                         （预填当前名）→「确认」/「取消」；校验失败在**行内**显示红字，绝不弹 alert。
 *
 * 触发器：approveListing(companyId) / rejectListing(companyId) / renameListedCompany(companyId, newName)。
 * 「驳回」在未达门槛的行上依然可用 —— 未达门槛的公司也要能被清理掉。
 */

/** 公司名长度上限（与 C# 侧 ExchangeStore.kListedCompanyNameMaxLength 必须一致）。 */
const NAME_MAX = 24;

/**
 * 禁止出现的字符：C0/C1 控制字符 + 换行类分隔符（U+0085 / U+2028 / U+2029）。
 * C# 侧同样拒绝，这里只是为了**即时**给出行内提示（不必等一个来回）。
 */
const NAME_FORBIDDEN = /[\u0000-\u001F\u007F-\u009F\u0085\u2028\u2029]/;

/**
 * 本地预校验（只有通过才下发触发器；C# 侧仍是权威，含查重与存档）。
 * 返回空串表示通过，否则返回**直接显示在行内**的中文原因。
 */
const validateRename = (raw: string, currentName: string, takenNames: string[]): string => {
  const name = (raw || "").trim();
  if (name.length === 0) {
    return "名称不能为空";
  }
  if (name.length > NAME_MAX) {
    return "名称最多 " + NAME_MAX + " 个字符（当前 " + name.length + " 个）";
  }
  if (NAME_FORBIDDEN.test(name)) {
    return "名称不能包含换行或控制字符";
  }

  const lower = name.toLowerCase();
  const current = (currentName || "").trim().toLowerCase();
  for (let i = 0; i < takenNames.length; i++) {
    const other = (takenNames[i] || "").trim();
    if (other.length === 0) {
      continue;
    }
    // 与自己当前的名字相同 ⇒ 不算重名（C# 侧同样只比对**其它**标的）。
    if (other.toLowerCase() === current) {
      continue;
    }
    if (other.toLowerCase() === lower) {
      return "已有同名公司：「" + other + "」";
    }
  }

  return "";
};


export const ListingTab = ({ snapshot }: { snapshot: RegulationSnapshot }) => {
  const listings = snapshot.listings;
  const pending = listings.pending;
  const listed = listings.listed;
  const eligibleCount = pending.filter((item) => item.eligible === true).length;

  // 【一键审批】的二次确认状态（避免误点）。
  const [confirmBulk, setConfirmBulk] = useState(false);
  const bulkActive = listings.bulkActive === true;
  const bulkReported = listings.bulkApproved > 0 || listings.bulkSkipped > 0;

  // 查重用的「已占用名字」池：已上市清单 + 主模组快照里的全部标的显示名
  // （主模组没装 / 快照还没到时只有前者，够用；C# 侧仍会再查一次）。
  const mainSnapshot = useValue(mergerBinding) as any;
  const takenNames: string[] = [];
  for (let i = 0; i < listed.length; i++) {
    takenNames.push(listed[i].name || "");
  }
  const mainAssets = mainSnapshot && Array.isArray(mainSnapshot.assets) ? mainSnapshot.assets : [];
  for (let i = 0; i < mainAssets.length; i++) {
    const displayName = mainAssets[i] && mainAssets[i].displayName;
    if (typeof displayName === "string" && displayName.length > 0) {
      takenNames.push(displayName);
    }
  }

  return (
    <>
      <Section title="IPO 状态">
        <div className={styles.cellRow}>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>IPO 是否开放</span>
            <span className={`${styles.cellValue} ${listings.ipoOpen ? styles.up : styles.down}`}>
              {listings.ipoOpen ? "开放申请" : "已暂停"}
            </span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>规模门槛（员工数）</span>
            <span className={styles.cellValue}>{formatInteger(listings.threshold)}</span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>待审批</span>
            <span className={styles.cellValue}>{`${formatInteger(pending.length)} 家`}</span>
          </div>
          <div className={styles.cell}>
            <span className={styles.cellLabel}>其中达门槛</span>
            <span className={styles.cellValue}>{`${formatInteger(eligibleCount)} 家`}</span>
          </div>
        </div>
        {!listings.ipoOpen ? (
          <div className={styles.hint}>
            当前 IPO 已被政策暂停（如「暂停 IPO」政策生效中）：批准会被跳过，需等政策到期或发布「恢复 IPO」。
          </div>
        ) : null}

        {/* 【一键审批】：二次确认 → 分批批准所有达门槛公司（C# 侧每 tick 最多 25 家）。 */}
        <div className={styles.cellRow}>
          {bulkActive ? (
            <span className={styles.hint}>
              {`正在分批批准… 已批准 ${formatInteger(listings.bulkApproved)} 家 / 跳过 ${formatInteger(listings.bulkSkipped)} 家，待注册 ${formatInteger(listings.bulkPending)} 家`}
            </span>
          ) : confirmBulk ? (
            <>
              <span className={styles.hint}>
                {`确认批准全部 ${formatInteger(eligibleCount)} 家达门槛公司？未达门槛的会被跳过（可在下方单独驳回）。`}
              </span>
              <MiniButton
                label="确认批准"
                onClick={() => {
                  setConfirmBulk(false);
                  approveAllEligible();
                }}
              />
              <MiniButton label="取消" muted onClick={() => setConfirmBulk(false)} />
            </>
          ) : (
            <>
              <MiniButton
                label={`一键审批（达标 ${formatInteger(eligibleCount)} 家）`}
                onClick={() => setConfirmBulk(true)}
              />
              {bulkReported ? (
                <span className={styles.hint}>
                  {`上次一键审批：批准 ${formatInteger(listings.bulkApproved)} 家 / 跳过 ${formatInteger(listings.bulkSkipped)} 家`}
                </span>
              ) : (
                <span className={styles.hint}>
                  一次批准所有已达门槛的公司；已上市与已驳回的会自动跳过（幂等）。
                </span>
              )}
            </>
          )}
        </div>
      </Section>

      {/* 全屏版式：两个列表各吃掉一半剩余高度（都是 flex: 1 1 auto），
          各自在卡片内部滚动；表头留在滚动容器外面，滚动时始终可见。 */}
      <Section
        title="待审批队列"
        extra={`${formatInteger(pending.length)} 家`}
        fill
        center={pending.length === 0}
      >
        {pending.length === 0 ? (
          <EmptyHint text="没有待审批的公司。公司规模成长到门槛后会自动进入这个队列。" />
        ) : (
          <>
            <div className={styles.auditHead}>
              <span className={`${styles.auditName} ${styles.th}`}>公司名</span>
              <span className={`${styles.auditSector} ${styles.th}`}>行业</span>
              <span className={`${styles.auditScale} ${styles.th}`}>规模</span>
              <span className={`${styles.auditEmployees} ${styles.th}`}>员工数</span>
              <span className={`${styles.auditSymbol} ${styles.th}`}>建议代码</span>
              <span className={`${styles.auditPrice} ${styles.th}`}>建议发行价</span>
              <span className={`${styles.auditGate} ${styles.th}`}>是否达门槛</span>
              <span className={`${styles.auditAction} ${styles.th}`}>操作</span>
            </div>
            <div className={`${styles.tableScroll} ${styles.listScroll}`}>
              {pending.map((item) => (
                <PendingRow
                  key={item.companyId}
                  item={item}
                  threshold={listings.threshold}
                  ipoOpen={listings.ipoOpen}
                />
              ))}
            </div>
          </>
        )}
      </Section>

      <Section
        title="已上市清单"
        extra={`${formatInteger(listed.length)} 只`}
        fill
        center={listed.length === 0}
      >
        {listed.length === 0 ? (
          <EmptyHint text="还没有本地公司上市。批准一家公司后，标的会出现在主模组行情里。" />
        ) : (
          <>
            <div className={styles.listedHead}>
              <span className={`${styles.cellCode} ${styles.th}`}>代码</span>
              <span className={`${styles.listedName} ${styles.th}`}>名称</span>
              <span className={`${styles.cellDay} ${styles.th}`}>上市游戏日</span>
              <span className={`${styles.listedPrice} ${styles.th}`}>当前价</span>
              <span className={`${styles.listedChange} ${styles.th}`}>涨跌幅</span>
              <span className={`${styles.listedActions} ${styles.th}`}>操作</span>
            </div>
            <div className={`${styles.tableScroll} ${styles.listScroll}`}>
              {listed.map((item) => (
                <ListedRow key={item.companyId} item={item} takenNames={takenNames} />
              ))}
            </div>
            <div className={styles.hint}>
              回购 / 增发只能对自己「持有」的股票提议，且与系统事件共用同一道闸门：同股 20 游戏日一次、
              全市场每日最多 1 次、每 12 游戏日最多 3 次。提议通过即当场生效（股本、公告与市场冲击一起落地）。
            </div>
          </>
        )}
      </Section>
    </>
  );
};

const PendingRow = ({
  item,
  threshold,
  ipoOpen,
}: {
  item: RegulationPendingListing;
  threshold: number;
  ipoOpen: boolean;
}) => {
  const eligible = item.eligible === true;
  const approveAllowed = eligible && ipoOpen;
  const gateText = eligible
    ? ipoOpen
      ? "符合门槛"
      : "符合门槛 · IPO 暂停"
    : item.reason || `员工数未达门槛（需 ${formatInteger(threshold)} 人）`;

  return (
    <div className={eligible ? styles.auditRow : styles.auditRowBlocked}>
      <span className={`${styles.auditName} ${styles.cellStrong}`}>
        <span
          className={styles.locateLink}
          title="点击定位到该公司地块（申请阶段公司实体已在城市中）"
          onClick={() => locateCompany(item.companyId)}
        >
          {item.name || "—"}
        </span>
      </span>
      <span className={styles.auditSector}>{item.sector || "—"}</span>
      <span className={styles.auditScale}>{formatInteger(item.scale)}</span>
      <span className={styles.auditEmployees}>{formatInteger(item.employees)}</span>
      <span className={styles.auditSymbol}>{item.suggestedSymbol || "—"}</span>
      <span className={styles.auditPrice}>{formatMoney(item.suggestedPrice)}</span>
      <span className={eligible ? styles.auditGateOk : styles.auditGateBlocked}>{gateText}</span>
      <span className={styles.auditAction}>
        <span className={approveAllowed ? styles.buttonSlot : styles.buttonSlotBlocked}>
          <MiniButton
            label="批准上市"
            onClick={() => {
              if (approveAllowed) {
                approveListing(item.companyId);
              }
            }}
          />
        </span>
        <span className={styles.buttonSlot}>
          <MiniButton label="驳回" muted onClick={() => rejectListing(item.companyId)} />
        </span>
      </span>
    </div>
  );
};

/**
 * 已上市清单的一行。**行内改名**（契约 §二十四 追加）：
 *
 *   [改名] → 该行原地变成 [输入框][确认][取消]，输入框预填当前名；
 *   校验失败 ⇒ 输入框下方**行内红字**（绝不 alert / 不弹窗）；
 *   Enter 确认、Escape 取消 ⇒ 走**原生 addEventListener("keydown")**：
 *   cohtml 下 React 的合成 onKeyDown 不保证能收到，官方 PDX Mods 界面同样用原生监听。
 *
 * 焦点用原生 `inputRef.current.focus()`（官方 ModsUI 也是 `f.current.focus()`）——
 * `<input type="text">` 在 cohtml 里是**可用**的（只有 `<input type="range">` 是禁区）。
 */
const ListedRow = ({ item, takenNames }: { item: RegulationListedCompany; takenNames: string[] }) => {
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState("");
  const [error, setError] = useState("");
  /**
   * 待确认的提议方向（0 = 没有待确认的动作）。
   *
   * 为什么要点两次：提议**当场生效**（改股本 + 出公告 + 打价格冲击），
   * 而且会消耗全市场"每日 1 次 / 每 12 游戏日 3 次"的额度 —— 误点一次的代价是
   * 接下来一整个游戏年都提不了。二次确认与「一键审批」同一套路，不弹窗。
   */
  const [pendingKind, setPendingKind] = useState(0);
  /**
   * 待确认的提议比例（%）。默认取档位中间那一档（7%）：
   * 5% 是必过的最低门槛、10% 是最激进的档，居中起步不容易"一看就知道点错了"。
   */
  const [pendingPercent, setPendingPercent] = useState(CAPITAL_ACTION_PERCENTS[1]);
  const inputRef = useRef<HTMLInputElement>(null);

  // 进入编辑态后立刻聚焦（用户可以直接打字，含中文输入法）。
  useEffect(() => {
    if (!editing) {
      return;
    }

    const node = inputRef.current;
    if (node) {
      node.focus();
    }
  }, [editing]);

  const applyRename = () => {
    const trimmed = (draft || "").trim();
    if (trimmed === (item.name || "").trim()) {
      // 名字没变：直接退出编辑态，不下发触发器。
      setError("");
      setEditing(false);
      return;
    }

    const nextError = validateRename(trimmed, item.name, takenNames);
    if (nextError) {
      setError(nextError);
      return;
    }

    setError("");
    setEditing(false);
    renameListedCompany(item.companyId, trimmed);
  };

  const cancelEdit = () => {
    setError("");
    setEditing(false);
  };

  /**
   * 提议回购 / 增发的二次确认（见上面 pendingKind 的注释）。
   * 确认后只下发一次触发器：规则判定（持仓门槛 + 比例区间 + 三道频率闸门）全在主模组，
   * 通过就当场生效，不通过就把原因写在顶部状态条（`statusMessage`）里。
   */
  const confirmPropose = () => {
    const kind = pendingKind;
    setPendingKind(0);
    if (kind !== 0) {
      requestCapitalAction(item.companyId, kind, pendingPercent);
    }
  };

  // Enter / Escape：**原生监听**（每次渲染重挂，闭包始终是最新的 draft）。
  useEffect(() => {
    if (!editing) {
      return;
    }

    const node = inputRef.current;
    if (!node) {
      return;
    }

    const onKeyDown = (event: any) => {
      const code = event && (event.key || event.keyCode);
      if (code === "Enter" || code === 13) {
        event.preventDefault();
        applyRename();
      } else if (code === "Escape" || code === "Esc" || code === 27) {
        event.preventDefault();
        cancelEdit();
      }
    };

    node.addEventListener("keydown", onKeyDown);
    return () => node.removeEventListener("keydown", onKeyDown);
  });

  if (editing) {
    return (
      <div className={`${styles.listedRow} ${styles.listedRowEdit}`}>
        <span className={`${styles.cellCode} ${styles.cellStrong}`}>{item.symbol || "—"}</span>
        <span className={styles.listedEditor}>
          <input
            ref={inputRef}
            className={error ? `${styles.nameInput} ${styles.nameInputError}` : styles.nameInput}
            type="text"
            value={draft}
            placeholder="新公司名（1-24 个字符）"
            onChange={(event: any) => {
              setDraft(event && event.target ? event.target.value : "");
              if (error) {
                setError("");
              }
            }}
          />
        </span>
        <span className={styles.listedActions}>
          <MiniButton label="确认" onClick={applyRename} />
          <MiniButton label="取消" muted onClick={cancelEdit} />
        </span>
        {error ? <span className={styles.nameError}>{error}</span> : null}
      </div>
    );
  }

  return (
    <div className={pendingKind === 0 ? styles.listedRow : `${styles.listedRow} ${styles.listedRowEdit}`}>
      <span className={`${styles.cellCode} ${styles.cellStrong}`}>{item.symbol || "—"}</span>
      <span className={styles.listedName}>
        <span
          className={styles.locateLink}
          title="点击定位到该公司地块"
          onClick={() => locateCompany(item.companyId)}
        >
          {item.name || "—"}
        </span>
      </span>
      <span className={styles.cellDay}>{formatDay(item.dayIndex)}</span>
      <span className={styles.listedPrice}>{formatMoney(item.price)}</span>
      <span className={`${styles.listedChange} ${toneClass(item.changePercent)}`}>
        {formatPercent(item.changePercent)}
      </span>
      <span className={styles.listedActions}>
        {pendingKind === 0 ? (
          <>
            <MiniButton
              label="改名"
              muted
              onClick={() => {
                setDraft(item.name || "");
                setError("");
                setEditing(true);
              }}
            />
            {/* 玩法第一批 ③：玩家主动提议（只能对自己持有的股票，门槛在主模组）。 */}
            <MiniButton
              label="回购"
              muted
              onClick={() => setPendingKind(CAPITAL_ACTION_BUYBACK)}
            />
            <MiniButton
              label="增发"
              muted
              onClick={() => setPendingKind(CAPITAL_ACTION_OFFERING)}
            />
          </>
        ) : (
          <>
            <MiniButton
              label={pendingKind === CAPITAL_ACTION_BUYBACK ? "确认回购" : "确认增发"}
              onClick={confirmPropose}
            />
            <MiniButton label="取消" muted onClick={() => setPendingKind(0)} />
          </>
        )}
      </span>
      {pendingKind === 0 ? null : (
        <span className={styles.proposeConfirm}>
          <span className={styles.proposeText}>
            {pendingKind === CAPITAL_ACTION_BUYBACK
              ? "确认对「" + (item.name || item.symbol || "") + "」提议回购注销"
              : "确认对「" + (item.name || item.symbol || "") + "」提议增发"}
            ，比例
          </span>
          <span className={styles.proposePercents}>
            {CAPITAL_ACTION_PERCENTS.map((percent) => (
              <button
                key={"propose-" + percent}
                className={
                  percent === pendingPercent
                    ? `${styles.proposePercent} ${styles.proposePercentActive}`
                    : styles.proposePercent
                }
                onClick={() => setPendingPercent(percent)}
              >
                {percent + "%"}
              </button>
            ))}
          </span>
          <span className={styles.proposeText}>
            （通过即当场生效，并占用本游戏日的提议额度）
          </span>
        </span>
      )}
    </div>
  );
};

