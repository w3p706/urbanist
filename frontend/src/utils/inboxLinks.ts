import type { RouteLocationRaw } from 'vue-router'
import type { InboxItemDto } from '@/types/models'

/**
 * Deep link of an inbox entry (GL-43), using the link formats that already exist:
 * - comments: same query as the e-mail digest (`commentTargetType` / `commentTargetId`)
 * - acceptance criterion: tab "Übergänge" of the area "Transformation" with the synchronization point opened
 *   (`syncPointId`, REQ-IA-06 TR-43; the id of the implementation event is accepted as well)
 * - overdue reviews: area "Qualität" (tab "Verantwortung") with the preset filter `overdue-reviews`
 *
 * Access is re-checked by the studio itself (R-04): without access it shows its normal 404 handling.
 */
export function inboxItemRoute(item: InboxItemDto): RouteLocationRaw {
  if (item.type === 'OverdueReviews') {
    return {
      name: 'project-quality',
      params: { projectId: item.projectId, tab: 'ownership' },
      query: { filter: 'overdue-reviews' },
    }
  }
  if (item.type === 'AcceptanceCriterion') {
    // REQ-IA-06 TR-43: the criteria are confirmed in the tab "Übergänge" of the area "Transformation"
    return {
      name: 'project-transformation',
      params: { projectId: item.projectId, tab: 'transitions' },
      query: { syncPointId: item.targetId ?? undefined },
    }
  }
  return {
    name: 'workspace',
    params: { projectId: item.projectId },
    query: {
      commentTargetType: item.targetType ?? undefined,
      commentTargetId: item.targetId ?? undefined,
    },
  }
}

export function inboxItemTitle(item: InboxItemDto): string {
  switch (item.type) {
    case 'Mention':
      return `${item.actorDisplayName ?? 'Jemand'} hat dich erwähnt`
    case 'ThreadReply':
      return `${item.actorDisplayName ?? 'Jemand'} hat geantwortet`
    case 'AcceptanceCriterion':
      return 'Abnahmekriterium offen'
    case 'OverdueReviews':
      return `${item.count ?? 0} ${item.count === 1 ? 'Review' : 'Reviews'} überfällig`
    default:
      return 'Mitteilung'
  }
}
