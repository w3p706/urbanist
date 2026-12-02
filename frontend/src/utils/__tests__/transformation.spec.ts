import { describe, expect, it } from 'vitest'
import type { SynchronizationPointDto } from '@/types/models'
import {
  axisCells,
  buildMarkers,
  buildSuccessionGroups,
  buildSuccessionLinks,
  canConfirmCriteria,
  clipSegment,
  compareGroupOf,
  comparePlateaus,
  computePhaseBar,
  computeRange,
  dayOfDate,
  defaultComparePlateaus,
  describePlateauCounts,
  describeSuccessionGap,
  exceptionGroupOf,
  findGapsBetween,
  filterSyncPoints,
  formatDay,
  groupExceptions,
  groupIntoLanes,
  matchesFocus,
  matchesSearch,
  mergeTransformationQuery,
  orderPlateaus,
  parseTransformationQuery,
  phaseAtDay,
  phaseBoundaries,
  plateauCounts,
  serializeTransformationQuery,
  successionGap,
  syncPointStatus,
  toDay,
  type PhaseSegment,
} from '@/utils/transformation'

const d = (iso: string) => toDay(iso)!
const TODAY = d('2027-01-15')

function segs(bar: { segments: PhaseSegment[] }) {
  return bar.segments.map((s) => `${s.phase}:${s.start === null ? '-' : formatDay(s.start)}→${s.end === null ? '-' : formatDay(s.end)}`)
}

describe('dates and period (TR-10)', () => {
  it('parses ISO dates to whole days and formats them as TT.MM.JJJJ', () => {
    expect(formatDay(d('2027-03-05'))).toBe('05.03.2027')
    expect(toDay(null)).toBeNull()
    expect(toDay('x')).toBeNull()
    expect(toDay('2027-03-05T10:00:00Z')).toBe(d('2027-03-05'))
  })

  it('uses the local calendar day as "today"', () => {
    expect(dayOfDate(new Date(2027, 0, 15, 23, 59))).toBe(TODAY)
  })

  it('starts at the beginning of the current month (12 months) or quarter (3 years)', () => {
    const month = computeRange('12m', 0, d('2027-05-20'))
    expect(formatDay(month.start)).toBe('01.05.2027')
    expect(formatDay(month.end)).toBe('01.05.2028')
    const quarter = computeRange('3y', 0, d('2027-05-20'))
    expect(formatDay(quarter.start)).toBe('01.04.2027')
    expect(formatDay(quarter.end)).toBe('01.04.2030')
  })

  it('moves by half a horizon', () => {
    expect(formatDay(computeRange('12m', 1, d('2027-05-20')).start)).toBe('01.11.2027')
    expect(formatDay(computeRange('12m', -1, d('2027-05-20')).start)).toBe('01.11.2026')
    expect(formatDay(computeRange('3y', 1, d('2027-05-20')).start)).toBe('01.10.2028')
  })

  it('has 12 axis cells; quarters are labelled "Q1 2027"', () => {
    const months = axisCells(computeRange('12m', 0, d('2027-05-20')))
    expect(months).toHaveLength(12)
    expect(months[0].label).toBe('Mai 2027')
    expect(months[1].label).toBe('Jun')
    expect(months[8].label).toBe('Jan 2028')
    const quarters = axisCells(computeRange('3y', 0, d('2027-05-20')))
    expect(quarters).toHaveLength(12)
    expect(quarters[0].label).toBe('Q2 2027')
    expect(quarters[11].label).toBe('Q1 2030')
  })
})

describe('phase bar (TR-11, A-02, A-03)', () => {
  it('A-02: planned until the introduction, introduction until go-live, then active to the edge', () => {
    const bar = computePhaseBar({
      plannedIntroductionStartDate: '2027-02-01',
      plannedGoLiveDate: '2027-05-01',
    })
    expect(segs(bar)).toEqual([
      'planned:-→01.02.2027',
      'introduction:01.02.2027→01.05.2027',
      'active:01.05.2027→-',
    ])
  })

  it('builds all four phases', () => {
    const bar = computePhaseBar({
      plannedIntroductionStartDate: '2027-02-01',
      plannedGoLiveDate: '2027-05-01',
      plannedPhaseOutStartDate: '2028-01-01',
      plannedRetirementDate: '2028-06-30',
    })
    expect(bar.segments.map((s) => s.phase)).toEqual(['planned', 'introduction', 'active', 'phaseOut'])
    expect(formatDay(bar.segments[3].end!)).toBe('30.06.2028')
  })

  it('A-03: an actual retirement date decides the boundary and the plan is kept as a deviation', () => {
    const bar = computePhaseBar({
      plannedGoLiveDate: '2025-01-01',
      plannedRetirementDate: '2027-03-31',
      actualRetirementDate: '2027-05-15',
    })
    const last = bar.segments[bar.segments.length - 1]
    expect(last.phase).toBe('active')
    expect(formatDay(last.end!)).toBe('15.05.2027')
    expect(bar.deviations).toEqual([{ boundary: 'retirement', planned: d('2027-03-31'), actual: d('2027-05-15') }])
  })

  it('an actual introduction date replaces the planned go-live', () => {
    const bar = computePhaseBar({ plannedGoLiveDate: '2027-05-01', actualIntroductionDate: '2027-06-01' })
    expect(segs(bar)).toEqual(['planned:-→01.06.2027', 'active:01.06.2027→-'])
    expect(bar.deviations[0].boundary).toBe('goLive')
  })

  it('has no deviation when actual and plan are equal', () => {
    const bar = computePhaseBar({ plannedRetirementDate: '2027-05-15', actualRetirementDate: '2027-05-15' })
    expect(bar.deviations).toEqual([])
  })

  it('missing boundaries: the adjacent phase continues to the next known boundary', () => {
    // no go-live: the introduction runs until the phase-out
    const bar = computePhaseBar({ plannedIntroductionStartDate: '2027-02-01', plannedPhaseOutStartDate: '2028-01-01' })
    expect(segs(bar)).toEqual(['planned:-→01.02.2027', 'introduction:01.02.2027→01.01.2028', 'phaseOut:01.01.2028→-'])
  })

  it('only a retirement date: the application has been active so far, with an open start', () => {
    const bar = computePhaseBar({ plannedRetirementDate: '2028-01-01' })
    expect(segs(bar)).toEqual(['active:-→01.01.2028'])
  })

  it('a retirement without phase-out ends the active phase', () => {
    const bar = computePhaseBar({ plannedGoLiveDate: '2020-01-01', plannedRetirementDate: '2028-01-01' })
    expect(segs(bar)).toEqual(['planned:-→01.01.2020', 'active:01.01.2020→01.01.2028'])
  })

  it('does not produce negative or empty segments for contradicting dates', () => {
    const bar = computePhaseBar({ plannedGoLiveDate: '2027-05-01', plannedPhaseOutStartDate: '2027-04-01' })
    for (const s of bar.segments) {
      if (s.start !== null && s.end !== null) expect(s.end).toBeGreaterThan(s.start)
    }
  })

  it('without any date but with lifecycle "Aktiv" a light bar runs through', () => {
    const bar = computePhaseBar({ lifecycleStatus: 'Active', endOfLifeDate: '2030-01-01' })
    expect(bar.light).toBe(true)
    expect(segs(bar)).toEqual(['active:-→-'])
  })

  it('without any date and another lifecycle there is no bar', () => {
    expect(computePhaseBar({ lifecycleStatus: 'Planned' }).segments).toEqual([])
    expect(computePhaseBar({}).segments).toEqual([])
  })

  it('clips a segment to the period and reports open and cut edges', () => {
    const range = computeRange('12m', 0, d('2027-05-20'))
    const bar = computePhaseBar({ plannedGoLiveDate: '2027-08-01' })
    const [planned, active] = bar.segments
    const p = clipSegment(planned, range)!
    expect(p.openLeft).toBe(true)
    expect(p.start).toBe(range.start)
    expect(formatDay(p.end)).toBe('01.08.2027')
    const a = clipSegment(active, range)!
    expect(a.openRight).toBe(true)
    expect(a.cutRight).toBe(true)
    expect(clipSegment({ phase: 'active', start: d('2020-01-01'), end: d('2021-01-01') }, range)).toBeNull()
  })

  it('finds the phase at a day', () => {
    const bar = computePhaseBar({ plannedGoLiveDate: '2027-05-01' })
    expect(phaseAtDay(bar, d('2027-04-30'))).toBe('planned')
    expect(phaseAtDay(bar, d('2027-05-01'))).toBe('active')
  })
})

describe('markers (TR-12, A-04)', () => {
  it('A-04: a vendor support end before the phase-out is highlighted', () => {
    const b = phaseBoundaries({ plannedGoLiveDate: '2020-01-01', plannedPhaseOutStartDate: '2028-01-01' })
    const markers = buildMarkers(b, [{ title: 'Oracle 19c', vendorSupportEndDate: '2027-06-30' }])
    expect(markers).toHaveLength(1)
    expect(markers[0].kind).toBe('support')
    expect(formatDay(markers[0].day)).toBe('30.06.2027')
    expect(markers[0].highlighted).toBe(true)
  })

  it('is not highlighted after the end of the application', () => {
    const b = phaseBoundaries({ plannedRetirementDate: '2027-01-01' })
    const markers = buildMarkers(b, [{ title: 'X', vendorSupportEndDate: '2028-01-01' }])
    expect(markers[0].highlighted).toBe(false)
  })

  it('combines technologies with the same date into one marker with a list', () => {
    const b = phaseBoundaries({})
    const markers = buildMarkers(b, [
      { title: 'A', vendorSupportEndDate: '2027-06-30' },
      { title: 'B', vendorSupportEndDate: '2027-06-30' },
      { title: 'C', vendorSupportEndDate: '2027-07-01' },
      { title: 'D', vendorSupportEndDate: null },
    ])
    expect(markers).toHaveLength(2)
    expect(markers[0].lines).toHaveLength(2)
  })

  it('adds the EoL date of the application', () => {
    const b = phaseBoundaries({ endOfLifeDate: '2029-12-31' })
    const markers = buildMarkers(b, [])
    expect(markers).toEqual([
      expect.objectContaining({ kind: 'eol', highlighted: false, day: d('2029-12-31') }),
    ])
  })
})

describe('focus and search (TR-16, A-07)', () => {
  const range = computeRange('12m', 0, TODAY) // 01.01.2027 – 01.01.2028

  it('"Alle" lets everything pass', () => {
    expect(matchesFocus({}, 'all', range)).toBe(true)
  })

  it('"Ablösungen": phase-out or retirement in the period, phasing out, successor, or retirement without successor', () => {
    expect(matchesFocus({ plannedRetirementDate: '2027-06-01' }, 'successions', range)).toBe(true)
    expect(matchesFocus({ plannedPhaseOutStartDate: '2027-06-01' }, 'successions', range)).toBe(true)
    expect(matchesFocus({ plannedRetirementDate: '2030-06-01' }, 'successions', range)).toBe(false)
    expect(matchesFocus({ lifecycleStatus: 'PhaseOut' }, 'successions', range)).toBe(true)
    expect(matchesFocus({ successors: [{}] }, 'successions', range)).toBe(true)
    expect(matchesFocus({ retiredWithoutSuccessor: true }, 'successions', range)).toBe(true)
    expect(matchesFocus({ lifecycleStatus: 'Active' }, 'successions', range)).toBe(false)
  })

  it('"Neueinführungen": introduction or go-live in the period, or lifecycle planned / in introduction', () => {
    expect(matchesFocus({ plannedIntroductionStartDate: '2027-03-01' }, 'introductions', range)).toBe(true)
    expect(matchesFocus({ plannedGoLiveDate: '2027-09-01' }, 'introductions', range)).toBe(true)
    expect(matchesFocus({ plannedGoLiveDate: '2020-09-01' }, 'introductions', range)).toBe(false)
    expect(matchesFocus({ lifecycleStatus: 'Planned' }, 'introductions', range)).toBe(true)
    expect(matchesFocus({ lifecycleStatus: 'Introduction' }, 'introductions', range)).toBe(true)
    expect(matchesFocus({ lifecycleStatus: 'Active' }, 'introductions', range)).toBe(false)
  })

  it('searches name and alias', () => {
    expect(matchesSearch({ title: 'Legacy-ERP', alias: 'SAP R/3' }, 'sap')).toBe(true)
    expect(matchesSearch({ title: 'Legacy-ERP', alias: '' }, 'erp')).toBe(true)
    expect(matchesSearch({ title: 'CRM' }, 'erp')).toBe(false)
    expect(matchesSearch({ title: 'CRM' }, '  ')).toBe(true)
  })
})

describe('lanes (TR-15, A-06)', () => {
  const rows = [
    { id: 'a', title: 'A', lanes: ['Finanzen', 'Vertrieb'] },
    { id: 'b', title: 'B', lanes: ['Vertrieb'] },
    { id: 'c', title: 'C', lanes: [] as string[] },
  ]
  const lanes = groupIntoLanes(
    rows,
    (r) => r.lanes.map((l) => ({ key: l, label: l })),
    { key: '__none__', label: 'Ohne Capability' },
    (x, y) => x.title.localeCompare(y.title),
  )

  it('creates one lane per key, the fallback lane last', () => {
    expect(lanes.map((l) => l.label)).toEqual(['Finanzen', 'Vertrieb', 'Ohne Capability'])
  })

  it('places a row with several lanes in each of them with the hint "auch in …"', () => {
    const finance = lanes[0].entries[0]
    expect(finance.row.id).toBe('a')
    expect(finance.alsoIn).toEqual(['Vertrieb'])
    const sales = lanes[1].entries
    expect(sales.map((e) => e.row.id)).toEqual(['a', 'b'])
    expect(sales[0].alsoIn).toEqual(['Finanzen'])
    expect(sales[1].alsoIn).toEqual([])
  })
})

describe('plateau order (TR-05, A-08)', () => {
  const p = (id: string, title = id) => ({ elementId: id, title })
  const link = (a: string, b: string) => ({ sourcePlateauElementId: a, targetPlateauElementId: b })

  it('A-08: chained plateaus in the order of the chain, the others alphabetically afterwards', () => {
    const order = orderPlateaus(
      [p('ziel', 'Ziel'), p('vision', 'Vision'), p('ist', 'Ist'), p('uebergang', 'Übergang')],
      [link('uebergang', 'ziel'), link('ist', 'uebergang')],
    )
    expect(order.map((x) => x.title)).toEqual(['Ist', 'Übergang', 'Ziel', 'Vision'])
  })

  it('is alphabetical without synchronization points', () => {
    expect(orderPlateaus([p('b', 'B'), p('a', 'A')], []).map((x) => x.title)).toEqual(['A', 'B'])
  })

  it('sorts independent chains alphabetically among themselves', () => {
    const order = orderPlateaus(
      [p('b2', 'B2'), p('a1', 'A1'), p('b1', 'B1'), p('a2', 'A2')],
      [link('b1', 'b2'), link('a1', 'a2')],
    )
    expect(order.map((x) => x.title)).toEqual(['A1', 'A2', 'B1', 'B2'])
  })

  it('a cycle makes the order alphabetical for all plateaus', () => {
    const order = orderPlateaus(
      [p('c', 'C'), p('a', 'A'), p('b', 'B'), p('x', 'X')],
      [link('c', 'a'), link('a', 'b'), link('b', 'c')],
    )
    expect(order.map((x) => x.title)).toEqual(['A', 'B', 'C', 'X'])
  })

  it('ignores links to plateaus that do not exist anymore', () => {
    const order = orderPlateaus([p('b', 'B'), p('a', 'A')], [link('gone', 'a')])
    expect(order.map((x) => x.title)).toEqual(['A', 'B'])
  })
})

describe('plateau comparison (TR-21, A-09)', () => {
  const status = (plateau: string, targetStatus: 'InTarget' | 'Transition' | 'OutOfTarget') => ({
    plateauElementId: plateau,
    targetStatus,
  })
  const item = (id: string, ...statuses: ReturnType<typeof status>[]) => ({ id, plateauStatuses: statuses })

  it('classifies by the status in "from" and "to"', () => {
    expect(compareGroupOf('OutOfTarget', 'InTarget')).toBe('comesIn')
    expect(compareGroupOf(null, 'InTarget')).toBe('comesIn')
    expect(compareGroupOf('InTarget', 'InTarget')).toBe('unchanged')
    expect(compareGroupOf('InTarget', 'Transition')).toBe('transition')
    expect(compareGroupOf(null, 'Transition')).toBe('transition')
    expect(compareGroupOf('InTarget', 'OutOfTarget')).toBe('drops')
    expect(compareGroupOf('Transition', 'OutOfTarget')).toBe('drops')
    expect(compareGroupOf('OutOfTarget', 'OutOfTarget')).toBe('unchanged')
    expect(compareGroupOf('InTarget', null)).toBe('unchanged')
    expect(compareGroupOf(null, null)).toBeNull()
  })

  it('A-09: an application "Im Zielbild" in Ist and "Ausserhalb" in Ziel falls away', () => {
    const b = item('B', status('ist', 'InTarget'), status('ziel', 'OutOfTarget'))
    const c = item('C', status('ist', 'OutOfTarget'), status('ziel', 'InTarget'))
    const e = item('E', status('other', 'InTarget'))
    const result = comparePlateaus([b, c, e], 'ist', 'ziel')
    expect(result.groups.drops.map((i) => i.id)).toEqual(['B'])
    expect(result.groups.comesIn.map((i) => i.id)).toEqual(['C'])
    expect(result.withoutStatus).toBe(1)
  })

  it('counts the status per plateau for the column header', () => {
    const items = [
      item('1', status('p', 'InTarget')),
      item('2', status('p', 'InTarget')),
      item('3', status('p', 'Transition')),
      item('4', status('p', 'OutOfTarget')),
      item('5'),
    ]
    const counts = plateauCounts(items, 'p')
    expect(counts).toEqual({ inTarget: 2, transition: 1, outOfTarget: 1 })
    expect(describePlateauCounts(counts)).toBe('2 im Zielbild · 1 im Übergang · 1 ausserhalb')
  })

  it('defaults to the active plateau and the next one', () => {
    const ordered = [{ elementId: 'a', title: 'A' }, { elementId: 'b', title: 'B' }, { elementId: 'c', title: 'C' }]
    expect(defaultComparePlateaus(ordered, 'b')).toEqual({ from: 'b', to: 'c' })
    expect(defaultComparePlateaus(ordered, null)).toEqual({ from: 'a', to: 'b' })
    expect(defaultComparePlateaus(ordered, 'c')).toEqual({ from: 'c', to: 'a' })
    expect(defaultComparePlateaus([], 'x')).toEqual({ from: null, to: null })
  })
})

describe('successions (TR-30, TR-31, A-10, A-11)', () => {
  it('A-10: the successor goes live after the predecessor is retired', () => {
    const gap = successionGap(d('2027-12-31'), d('2028-03-01'))
    expect(gap).toEqual({ kind: 'gap', successorGoLive: d('2028-03-01') })
    expect(describeSuccessionGap(gap)).toBe('Lücke: Nachfolger erst ab 01.03.2028 produktiv')
  })

  it('has no gap if the successor is productive in time', () => {
    expect(successionGap(d('2027-12-31'), d('2027-12-31'))).toEqual({ kind: 'ok' })
    expect(describeSuccessionGap({ kind: 'ok' })).toBeNull()
  })

  it('reports incomplete dates', () => {
    expect(successionGap(null, d('2027-01-01'))).toEqual({ kind: 'incomplete' })
    expect(successionGap(d('2027-01-01'), null)).toEqual({ kind: 'incomplete' })
    expect(describeSuccessionGap({ kind: 'incomplete' })).toBe('Termine unvollständig')
  })

  const succ = (id: string, title: string) => ({ successorElementId: id, successorTitle: title, scope: '' })
  const apps = [
    { elementId: 'v', title: 'V', plannedRetirementDate: '2027-12-31', successors: [succ('n', 'N')] },
    { elementId: 'n', title: 'N', plannedGoLiveDate: '2028-03-01' },
    { elementId: 'c', title: 'C', lifecycleStatus: 'PhaseOut' as const },
    { elementId: 'w', title: 'W', plannedRetirementDate: '2027-01-01', retiredWithoutSuccessor: true },
    { elementId: 'x', title: 'X', plannedRetirementDate: '2026-06-01' },
    { elementId: 'y', title: 'Y', lifecycleStatus: 'Active' as const },
  ]

  it('groups into replaced, open succession and retirement without successor', () => {
    const groups = buildSuccessionGroups(apps)
    expect(groups.replaced).toHaveLength(1)
    expect(groups.replaced[0].lines[0].gap.kind).toBe('gap')
    expect(groups.open.map((a) => a.elementId)).toEqual(['x', 'c']) // earliest retirement first, without date last
    expect(groups.withoutSuccessor.map((a) => a.elementId)).toEqual(['w'])
  })

  it('A-11: an application phasing out without successor has an open succession', () => {
    expect(buildSuccessionGroups(apps).open.some((a) => a.elementId === 'c')).toBe(true)
  })

  it('links the end of the predecessor with the beginning of the successor', () => {
    const links = buildSuccessionLinks(apps)
    expect(links).toEqual([
      { predecessorId: 'v', successorId: 'n', fromDay: d('2027-12-31'), toDay: d('2028-03-01') },
    ])
  })
})

describe('synchronization points (TR-13, TR-40, A-05)', () => {
  const criterion = (over: Partial<SynchronizationPointDto['criteria'][number]> = {}) =>
    ({
      id: 'c',
      isFulfilled: false,
      responsibleUserId: null,
      responsibleTeamId: null,
      ...over,
    }) as SynchronizationPointDto['criteria'][number]
  const sp = (over: Partial<SynchronizationPointDto> = {}): SynchronizationPointDto =>
    ({
      id: 's',
      elementId: 'e',
      elementTitle: 'Event',
      targetDate: null,
      approverUserId: null,
      criteria: [],
      ...over,
    }) as SynchronizationPointDto

  it('A-05: target date passed and 2 / 3 fulfilled is overdue', () => {
    const point = sp({
      targetDate: '2027-01-14',
      criteria: [criterion({ isFulfilled: true }), criterion({ isFulfilled: true }), criterion()],
    })
    expect(syncPointStatus(point, TODAY)).toBe('overdue')
  })

  it('is fulfilled when all criteria are, whatever the date', () => {
    const point = sp({ targetDate: '2020-01-01', criteria: [criterion({ isFulfilled: true })] })
    expect(syncPointStatus(point, TODAY)).toBe('fulfilled')
  })

  it('is open before the target date or without a date; no criteria is never fulfilled', () => {
    expect(syncPointStatus(sp({ targetDate: '2027-01-15', criteria: [criterion()] }), TODAY)).toBe('open')
    expect(syncPointStatus(sp({ criteria: [criterion()] }), TODAY)).toBe('open')
    expect(syncPointStatus(sp({ criteria: [] }), TODAY)).toBe('open')
    expect(syncPointStatus(sp({ targetDate: '2020-01-01', criteria: [] }), TODAY)).toBe('overdue')
  })

  it('filters and sorts by target date, points without a date last', () => {
    const points = [
      sp({ id: '1', elementTitle: 'Ohne', targetDate: null, criteria: [criterion()] }),
      sp({ id: '2', elementTitle: 'Spät', targetDate: '2027-09-01', criteria: [criterion()] }),
      sp({ id: '3', elementTitle: 'Überfällig', targetDate: '2026-12-01', criteria: [criterion()] }),
      sp({ id: '4', elementTitle: 'Fertig', targetDate: '2027-02-01', criteria: [criterion({ isFulfilled: true })] }),
    ]
    const ids = (f: Parameters<typeof filterSyncPoints>[1]) =>
      filterSyncPoints(points, f, TODAY, null, new Set()).map((p) => p.id)
    expect(ids('all')).toEqual(['3', '4', '2', '1'])
    expect(ids('open')).toEqual(['3', '2', '1'])
    expect(ids('overdue')).toEqual(['3'])
  })

  it('"Mir zugeordnet": approver, responsible person or responsible team of the user', () => {
    const points = [
      sp({ id: 'approver', approverUserId: 'u1' }),
      sp({ id: 'person', criteria: [criterion({ responsibleUserId: 'u1' })] }),
      sp({ id: 'team', criteria: [criterion({ responsibleTeamId: 't1' })] }),
      sp({ id: 'other', approverUserId: 'u2', criteria: [criterion({ responsibleTeamId: 't2' })] }),
    ]
    const mine = filterSyncPoints(points, 'mine', TODAY, 'u1', new Set(['t1'])).map((p) => p.id)
    expect(mine.sort()).toEqual(['approver', 'person', 'team'])
    expect(filterSyncPoints(points, 'mine', TODAY, null, new Set(['t1']))).toEqual([])
  })
})

describe('"Als erfüllt markieren" per role (R-02, A-13)', () => {
  it('is only available to editors', () => {
    expect(canConfirmCriteria('Editor')).toBe(true)
    expect(canConfirmCriteria('Commenter')).toBe(false)
    expect(canConfirmCriteria('Viewer')).toBe(false)
    expect(canConfirmCriteria(null)).toBe(false)
    expect(canConfirmCriteria(undefined)).toBe(false)
  })
})

describe('exceptions (TR-50, A-14)', () => {
  const ex = (title: string, expiresAt: string | null, isOpen = true) => ({ title, expiresAt, isOpen })

  it('A-14: an open exception that expired yesterday is "Abgelaufen"', () => {
    expect(exceptionGroupOf(ex('x', '2027-01-14'), TODAY)).toBe('expired')
    expect(exceptionGroupOf(ex('x', '2027-01-15'), TODAY)).toBe('expiring')
    expect(exceptionGroupOf(ex('x', '2027-04-15'), TODAY)).toBe('expiring') // day 90
    expect(exceptionGroupOf(ex('x', '2027-04-16'), TODAY)).toBe('open')
    expect(exceptionGroupOf(ex('x', null), TODAY)).toBe('open')
    expect(exceptionGroupOf(ex('x', '2020-01-01', false), TODAY)).toBe('closed')
  })

  it('sorts inside the groups by expiry date, without date last', () => {
    const groups = groupExceptions(
      [ex('c', '2027-02-10'), ex('a', '2027-01-20'), ex('z', null), ex('old', '2026-01-01'), ex('older', '2025-01-01')],
      TODAY,
    )
    expect(groups.expired.map((e) => e.title)).toEqual(['older', 'old'])
    expect(groups.expiring.map((e) => e.title)).toEqual(['a', 'c'])
    expect(groups.open.map((e) => e.title)).toEqual(['z'])
  })
})

describe('URL state (TR-02, A-15)', () => {
  it('A-15: horizon and focus survive a round trip through the URL', () => {
    const state = parseTransformationQuery({ horizon: '3y', focus: 'introductions' })
    expect(state.horizon).toBe('3y')
    expect(state.focus).toBe('introductions')
    expect(serializeTransformationQuery(state)).toEqual({ horizon: '3y', focus: 'introductions' })
  })

  it('writes only what differs from the default and drops unknown values', () => {
    expect(serializeTransformationQuery(parseTransformationQuery({}))).toEqual({})
    const state = parseTransformationQuery({ horizon: 'x', focus: 'y', perspective: 'z', offset: 'abc', mode: 'q' })
    expect(serializeTransformationQuery(state)).toEqual({})
  })

  it('keeps the other parameters of the URL when merging', () => {
    const state = parseTransformationQuery({ perspective: 'capability', links: '0', q: 'erp' })
    expect(state.showSuccessions).toBe(false)
    expect(mergeTransformationQuery({ syncPointId: 'abc', horizon: '3y' }, state)).toEqual({
      syncPointId: 'abc',
      perspective: 'capability',
      links: '0',
      q: 'erp',
    })
  })

  it('keeps the filter of the transitions and the grouping of the exceptions', () => {
    const state = parseTransformationQuery({ show: 'overdue', exdept: '1' })
    expect(state.transitionFilter).toBe('overdue')
    expect(state.exceptionsByDepartment).toBe(true)
    expect(serializeTransformationQuery(state)).toEqual({ show: 'overdue', exdept: '1' })
    expect(parseTransformationQuery({ show: 'x' }).transitionFilter).toBe('all')
  })

  it('clamps the offset', () => {
    expect(parseTransformationQuery({ offset: '999' }).offset).toBe(40)
    expect(parseTransformationQuery({ offset: '-3' }).offset).toBe(-3)
  })
})

describe('modelled gaps (TR-22)', () => {
  const gap = (id: string, title: string) => ({ id, title, elementType: 'ArchiMate_Gap', description: '' })
  const rel = (a: string, b: string) => ({ sourceElementId: a, targetElementId: b })

  it('finds gaps connected to both plateaus, in either direction', () => {
    const elements = [gap('g1', 'Zeta'), gap('g2', 'Alpha'), gap('g3', 'Nur eins'), { id: 'x', title: 'X', elementType: 'ArchiMate_Node' }]
    const rels = [rel('ist', 'g1'), rel('g1', 'ziel'), rel('g2', 'ist'), rel('ziel', 'g2'), rel('ist', 'g3'), rel('ist', 'x'), rel('x', 'ziel')]
    expect(findGapsBetween(elements, rels, 'ist', 'ziel').map((g) => g.id)).toEqual(['g2', 'g1'])
  })

  it('finds nothing without two different plateaus', () => {
    const elements = [gap('g1', 'G')]
    const rels = [rel('ist', 'g1'), rel('g1', 'ziel')]
    expect(findGapsBetween(elements, rels, 'ist', 'ist')).toEqual([])
    expect(findGapsBetween(elements, rels, null, 'ziel')).toEqual([])
  })
})
