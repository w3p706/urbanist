/**
 * Pure helpers for the radial node action menu on the diagram canvas: role-based action model, button placement,
 * viewport clamping and the "pills" submenu layout. Kept free of Vue so it can be unit tested.
 *
 * Angles are in degrees, measured clockwise from 12 o'clock (screen coordinates, y grows downwards).
 */

export type RadialActionId = 'edit' | 'comments' | 'views' | 'impact' | 'ai' | 'remove'

export interface RadialAction {
  id: RadialActionId
  /** German label shown in the hub and used as accessible name. */
  label: string
  disabled: boolean
  disabledReason?: string
  /** Toggle state (impact analysis running for this element). */
  active?: boolean
  destructive?: boolean
  /** Opens a pills submenu instead of acting directly. */
  hasSubmenu?: boolean
}

export interface RadialActionContext {
  canEditElement: boolean
  canComment: boolean
  canEditViewContent: boolean
  hasStagedAiDraft: boolean
  otherViewCount: number
  impactActiveForElement: boolean
}

export function buildRadialActions(ctx: RadialActionContext): RadialAction[] {
  const actions: RadialAction[] = [
    {
      id: 'edit',
      label: ctx.canEditElement ? 'Bearbeiten …' : 'Details ansehen …',
      disabled: false,
    },
  ]
  if (ctx.canComment) {
    actions.push({ id: 'comments', label: 'Kommentare', disabled: false })
  }
  actions.push({
    id: 'views',
    label: 'Zu anderer View',
    disabled: ctx.otherViewCount === 0,
    disabledReason: ctx.otherViewCount === 0 ? 'In keiner anderen View' : undefined,
    hasSubmenu: ctx.otherViewCount > 0,
  })
  actions.push(
    ctx.impactActiveForElement
      ? { id: 'impact', label: 'Auswirkung ausblenden', disabled: false, active: true }
      : { id: 'impact', label: 'Auswirkung anzeigen', disabled: false, hasSubmenu: true },
  )
  actions.push({ id: 'ai', label: 'Mit KI besprechen', disabled: false })
  if (ctx.canEditViewContent) {
    actions.push({
      id: 'remove',
      label: 'Aus dieser View entfernen',
      disabled: ctx.hasStagedAiDraft,
      disabledReason: ctx.hasStagedAiDraft ? 'Nicht möglich, solange ein KI-Entwurf offen ist' : undefined,
      destructive: true,
    })
  }
  return actions
}

export interface Point {
  x: number
  y: number
}

export interface ViewportSize {
  width: number
  height: number
}

export function polarToPoint(cx: number, cy: number, radius: number, deg: number): Point {
  const rad = (deg * Math.PI) / 180
  return { x: cx + radius * Math.sin(rad), y: cy - radius * Math.cos(rad) }
}

export interface RadialButtonSlot {
  /** Direction of the button from the menu centre (degrees, clockwise from 12 o'clock). */
  midDeg: number
  /** Centre of the button. */
  center: Point
}

/** Places `count` round buttons evenly on a circle of radius `orbit`, the first one at 12 o'clock. */
export function layoutRadialButtons(count: number, cx: number, cy: number, orbit: number): RadialButtonSlot[] {
  if (count <= 0) return []
  const step = 360 / count
  return Array.from({ length: count }, (_, i) => ({
    midDeg: i * step,
    center: polarToPoint(cx, cy, orbit, i * step),
  }))
}

/** Moves the menu centre so a circle of `radius` stays inside the viewport (with margin). */
export function clampMenuCenter(anchor: Point, radius: number, viewport: ViewportSize, margin = 8): Point {
  const min = radius + margin
  const clamp = (v: number, max: number) => (max < 2 * min ? max / 2 : Math.min(Math.max(v, min), max - min))
  return { x: clamp(anchor.x, viewport.width), y: clamp(anchor.y, viewport.height) }
}

export interface PillLayoutOptions {
  pillHeight: number
  /** Vertical gap between pills. */
  gap: number
  /** Horizontal distance between ring edge and pill. */
  offset: number
  /** Estimated maximum pill width, used to decide on which side there is room. */
  maxPillWidth: number
  margin?: number
}

export interface PillLayout {
  side: 'left' | 'right'
  /**
   * Per pill: `x` is the edge touching the ring (left edge for side "right", right edge for side "left"),
   * `y` the top edge.
   */
  items: Point[]
}

/**
 * Stacks `count` pills next to the ring segment at `midDeg`, hugging the ring outline so they fan out like steps.
 * The pills go to the side the segment points to, unless there is no room there.
 */
export function layoutPills(
  center: Point,
  ringRadius: number,
  midDeg: number,
  count: number,
  viewport: ViewportSize,
  opts: PillLayoutOptions,
): PillLayout {
  const margin = opts.margin ?? 8
  const normalized = ((midDeg % 360) + 360) % 360
  let side: 'left' | 'right' = normalized <= 180 ? 'right' : 'left'
  const reach = ringRadius + opts.offset + opts.maxPillWidth + margin
  const roomRight = viewport.width - center.x >= reach
  const roomLeft = center.x >= reach
  if (side === 'right' && !roomRight && roomLeft) side = 'left'
  else if (side === 'left' && !roomLeft && roomRight) side = 'right'

  const anchorY = polarToPoint(center.x, center.y, ringRadius, midDeg).y
  const totalHeight = count * opts.pillHeight + Math.max(0, count - 1) * opts.gap
  let top = anchorY - totalHeight / 2
  top = Math.min(Math.max(top, margin), Math.max(margin, viewport.height - margin - totalHeight))

  const hugRadius = ringRadius + opts.offset
  const items: Point[] = []
  for (let i = 0; i < count; i++) {
    const y = top + i * (opts.pillHeight + opts.gap)
    const dy = y + opts.pillHeight / 2 - center.y
    const dx = Math.abs(dy) < hugRadius ? Math.sqrt(hugRadius * hugRadius - dy * dy) : 0
    const x = side === 'right' ? center.x + Math.max(dx, opts.offset) : center.x - Math.max(dx, opts.offset)
    items.push({ x, y })
  }
  return { side, items }
}

/** Minimum on-screen size of a node before the hover gear is offered (small symbols use right-click). */
export const NODE_GEAR_MIN_SIZE = { width: 120, height: 60 } as const

export function shouldShowNodeGear(
  rect: { width: number; height: number },
  min: { width: number; height: number } = NODE_GEAR_MIN_SIZE,
): boolean {
  return rect.width >= min.width && rect.height >= min.height
}

/** Next enabled index in `delta` direction, wrapping around. Returns `from` if nothing else is enabled. */
export function nextEnabledIndex(actions: readonly { disabled: boolean }[], from: number, delta: 1 | -1): number {
  const n = actions.length
  if (n === 0) return -1
  for (let step = 1; step <= n; step++) {
    const idx = (((from + delta * step) % n) + n) % n
    if (!actions[idx].disabled) return idx
  }
  return from
}

export function firstEnabledIndex(actions: readonly { disabled: boolean }[]): number {
  return actions.findIndex((a) => !a.disabled)
}
