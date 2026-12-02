import type { OwnedEntityItemDto } from '@/types/models'

export interface EntityCardActions {
  /** Edit description (and status for views). */
  quickEdit: boolean
  /** Confirm the review (elements only). */
  review: boolean
  assignOwner: boolean
  /** Opening is always possible: the card was resolved with live read access. */
  open: boolean
}

/**
 * Which action buttons a quality card shows. Driven by the live permissions the server resolved for the
 * current user (`canEdit`, `canAssignOwner`); minimal cards (elements without owner relevance) only offer "open".
 */
export function entityCardActions(
  item: Pick<OwnedEntityItemDto, 'entityKind' | 'canEdit' | 'canAssignOwner'>,
  minimal = false,
): EntityCardActions {
  if (minimal) {
    return { quickEdit: false, review: false, assignOwner: false, open: true }
  }
  return {
    quickEdit: item.canEdit,
    review: item.canEdit && item.entityKind === 'Element',
    assignOwner: item.canAssignOwner,
    open: true,
  }
}
