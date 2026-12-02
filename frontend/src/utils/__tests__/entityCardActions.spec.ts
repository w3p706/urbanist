import { describe, expect, it } from 'vitest'
import { entityCardActions } from '@/utils/entityCardActions'

describe('entityCardActions', () => {
  it('offers every action to an editor who may assign owners', () => {
    expect(entityCardActions({ entityKind: 'Element', canEdit: true, canAssignOwner: true })).toEqual({
      quickEdit: true,
      review: true,
      assignOwner: true,
      open: true,
    })
  })

  it('hides all write actions without edit rights, but keeps opening', () => {
    expect(entityCardActions({ entityKind: 'Element', canEdit: false, canAssignOwner: false })).toEqual({
      quickEdit: false,
      review: false,
      assignOwner: false,
      open: true,
    })
  })

  it('does not offer a review for views', () => {
    const actions = entityCardActions({ entityKind: 'View', canEdit: true, canAssignOwner: false })
    expect(actions.quickEdit).toBe(true)
    expect(actions.review).toBe(false)
    expect(actions.assignOwner).toBe(false)
  })

  it('treats owner assignment independently from content editing', () => {
    const actions = entityCardActions({ entityKind: 'Element', canEdit: false, canAssignOwner: true })
    expect(actions.quickEdit).toBe(false)
    expect(actions.assignOwner).toBe(true)
  })

  it('reduces minimal cards (elements without owner relevance) to opening', () => {
    expect(entityCardActions({ entityKind: 'Element', canEdit: true, canAssignOwner: true }, true)).toEqual({
      quickEdit: false,
      review: false,
      assignOwner: false,
      open: true,
    })
  })
})
