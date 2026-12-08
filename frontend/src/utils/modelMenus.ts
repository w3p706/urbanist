/**
 * Entries of the menus "+ Neu ▾" (explorer) and "Einfügen ▾" (canvas toolbar) of the area "Modell" with their
 * availability (REQ-IA-02 MO-02, MO-11). Pure so that visibility and disabling by role and state stay testable.
 */

export type MenuEntryId = string

export interface MenuEntry {
  id: MenuEntryId
  label: string
  disabled: boolean
  /** Tooltip with the reason when the entry is disabled. */
  reason?: string
  /** Separator above this entry. */
  separatorBefore?: boolean
}

export interface NewMenuState {
  /** Role "Bearbeiten" (R-01). */
  canEdit: boolean
  /** New models may only be created with this right (as the button it replaces). The JSON import lives in the empty state. */
  canManageProject: boolean
  hasModelRoot: boolean
  /** Whether a package can be created in the marked model or package. */
  canCreatePackage: boolean
  /** Whether at least one editable package exists for importing a view from JSON. */
  hasEditablePackage?: boolean
}

export const NEW_MENU_REASONS = {
  needsModel: 'Lege zuerst ein Modell an.',
  needsManage: 'Dafür fehlt dir das Recht, den Workspace zu verwalten.',
  needsPackageRight: 'Du darfst in diesem Package keine Packages anlegen.',
} as const

/** Entries of "+ Neu ▾"; empty when the menu is not shown at all (no right to edit). */
export function newMenuEntries(state: NewMenuState): MenuEntry[] {
  if (!state.canEdit) return []
  const needsModel = (extra: { disabled: boolean; reason?: string } = { disabled: false }) =>
    !state.hasModelRoot
      ? { disabled: true, reason: NEW_MENU_REASONS.needsModel }
      : extra
  const entries: MenuEntry[] = [
    {
      id: 'model',
      label: 'Modell …',
      disabled: !state.canManageProject,
      reason: state.canManageProject ? undefined : NEW_MENU_REASONS.needsManage,
    },
    {
      id: 'package',
      label: 'Package …',
      ...needsModel(
        state.canCreatePackage
          ? { disabled: false }
          : { disabled: true, reason: NEW_MENU_REASONS.needsPackageRight },
      ),
    },
    { id: 'view', label: 'View …', ...needsModel() },
    { id: 'element', label: 'Element …', ...needsModel() },
    { id: 'catalog', label: 'Aus Katalog übernehmen …', disabled: false, separatorBefore: true },
  ]
  if (state.hasModelRoot && state.hasEditablePackage) {
    entries.push({ id: 'import-view', label: 'View aus JSON importieren …', disabled: false })
  }
  return entries
}

export interface InsertMenuState {
  /** `canEditActiveViewContent` */
  canEditViewContent: boolean
  hasStagedAiDraft: boolean
  /** Number of representations in the open view. */
  nodeCount: number
}

export const INSERT_MENU_REASONS = {
  needsTwoNodes: 'Platziere zuerst mindestens zwei Elemente.',
  stagedDraft: 'Während der KI-Entwurfsvorschau nicht verfügbar.',
} as const

/** Entries of "Einfügen ▾"; empty when the menu is not shown (no right to edit the view content). */
export function insertMenuEntries(state: InsertMenuState): MenuEntry[] {
  if (!state.canEditViewContent) return []
  const staged = state.hasStagedAiDraft
  const stagedReason = staged ? INSERT_MENU_REASONS.stagedDraft : undefined
  const relationshipDisabled = staged || state.nodeCount < 2
  return [
    { id: 'new-element', label: 'Neues Element …', disabled: staged, reason: stagedReason },
    { id: 'existing-element', label: 'Vorhandenes Element …', disabled: staged, reason: stagedReason },
    { id: 'catalog', label: 'Aus Katalog …', disabled: staged, reason: stagedReason },
    {
      id: 'relationship',
      label: 'Beziehung …',
      disabled: relationshipDisabled,
      reason: staged ? INSERT_MENU_REASONS.stagedDraft : state.nodeCount < 2 ? INSERT_MENU_REASONS.needsTwoNodes : undefined,
      separatorBefore: true,
    },
  ]
}

export interface ArrangeMenuState {
  /** `canEditActiveViewContent` */
  canEditViewContent: boolean
  hasStagedAiDraft: boolean
  isBusy: boolean
  /** Number of representations in the open view. */
  nodeCount: number
}

export const ARRANGE_MENU_REASONS = {
  needsTwoNodes: 'Platziere zuerst mindestens zwei Elemente.',
  stagedDraft: 'Während der KI-Entwurfsvorschau nicht verfügbar.',
  busy: 'Layout wird gerade aktualisiert.',
} as const

/** Entries of "Anordnen ▾"; empty when the menu is not shown (no right to edit the view content). */
export function arrangeMenuEntries(state: ArrangeMenuState): MenuEntry[] {
  if (!state.canEditViewContent) return []
  const reason = state.hasStagedAiDraft
    ? ARRANGE_MENU_REASONS.stagedDraft
    : state.isBusy
      ? ARRANGE_MENU_REASONS.busy
      : state.nodeCount < 2
        ? ARRANGE_MENU_REASONS.needsTwoNodes
        : undefined
  const disabled = Boolean(reason)
  return [
    { id: 'align-rows', label: 'Zeilen ausrichten', disabled, reason },
    { id: 'ai-layout', label: 'KI-Layout', disabled, reason },
  ]
}
