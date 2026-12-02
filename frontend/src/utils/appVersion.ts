import { formatAppVersionTooltip } from '@/utils/appVersionFormat'

export const APP_VERSION = __APP_VERSION__
export const APP_COMMIT_SHA = __APP_COMMIT_SHA__
export const APP_VERSION_TOOLTIP = formatAppVersionTooltip(APP_VERSION, APP_COMMIT_SHA)
