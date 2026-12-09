import { describe, expect, it } from 'vitest'
import { AVATAR_COLORS, avatarColorFor, avatarInitials } from '@/utils/userAvatar'

describe('userAvatar', () => {
  it('returns the same colour for the same user id', () => {
    expect(avatarColorFor('user-1')).toBe(avatarColorFor('user-1'))
  })

  it('always picks a colour from the palette', () => {
    for (const id of ['a', 'user-1', '3f2c1d9e-7b1a-4c55-8d0e-123456789abc', '']) {
      expect(AVATAR_COLORS).toContain(avatarColorFor(id))
    }
  })

  it('keeps violet and indigo out of the palette', () => {
    expect(AVATAR_COLORS).not.toContain('#6366f1')
    expect(AVATAR_COLORS).not.toContain('#7c3aed')
  })

  it('builds initials from two words or one name', () => {
    expect(avatarInitials('Fabian Heusser')).toBe('FH')
    expect(avatarInitials('  alice  ')).toBe('AL')
    expect(avatarInitials('')).toBe('?')
  })
})
