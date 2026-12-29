// The choices offered by the media studio's benches, and the settings they fill in.

export type MediaTab = 'image' | 'video' | 'voice'
export type ImagePlatform = 'dalle3' | 'midjourney' | 'stable-diffusion'
export type ImageStyle = 'photorealistic' | 'digital-art' | 'anime' | '3d-render' | 'oil-painting' | 'watercolor' | 'sketch' | 'cinematic'
export type AspectRatio = '1:1' | '16:9' | '9:16' | '4:3' | '3:4' | '21:9'
export type VideoType = 'explainer' | 'tutorial' | 'advertisement' | 'documentary' | 'social-media' | 'testimonial'

export interface ImagePromptSettings {
  platform: ImagePlatform
  subject: string
  style: ImageStyle
  aspectRatio: AspectRatio
  lighting: string
  cameraAngle: string
  mood: string
  details: string
}

export interface VideoScriptSettings {
  videoType: VideoType
  topic: string
  duration: string
  targetAudience: string
  tone: string
  keyPoints: string
}

export const PLATFORMS = [
  { value: 'dalle3' as ImagePlatform,           label: 'ChatGPT (OpenAI)', icon: 'bi-cpu',        desc: 'Best for realism & creativity' },
  { value: 'midjourney' as ImagePlatform,        label: 'Midjourney',       icon: 'bi-palette2',   desc: 'Best for stylised art' },
  { value: 'stable-diffusion' as ImagePlatform,  label: 'Stable Diffusion', icon: 'bi-stars',      desc: 'Best for customisation' },
]

export const STYLES = [
  { value: 'photorealistic' as ImageStyle, label: 'Photorealistic', icon: 'bi-camera' },
  { value: 'digital-art'    as ImageStyle, label: 'Digital Art',    icon: 'bi-display' },
  { value: 'anime'          as ImageStyle, label: 'Anime',          icon: 'bi-star' },
  { value: '3d-render'      as ImageStyle, label: '3D Render',      icon: 'bi-box' },
  { value: 'oil-painting'   as ImageStyle, label: 'Oil Painting',   icon: 'bi-brush' },
  { value: 'watercolor'     as ImageStyle, label: 'Watercolor',     icon: 'bi-droplet' },
  { value: 'sketch'         as ImageStyle, label: 'Sketch',         icon: 'bi-pencil' },
  { value: 'cinematic'      as ImageStyle, label: 'Cinematic',      icon: 'bi-film' },
]

export const RATIOS: { value: AspectRatio; w: number; h: number }[] = [
  { value: '1:1',  w: 20, h: 20 },
  { value: '16:9', w: 28, h: 16 },
  { value: '9:16', w: 16, h: 28 },
  { value: '4:3',  w: 24, h: 18 },
  { value: '3:4',  w: 18, h: 24 },
  { value: '21:9', w: 32, h: 13 },
]

export const VIDEO_TYPES = [
  { value: 'explainer'     as VideoType, label: 'Explainer',   icon: 'bi-lightbulb' },
  { value: 'tutorial'      as VideoType, label: 'Tutorial',    icon: 'bi-mortarboard' },
  { value: 'advertisement' as VideoType, label: 'Ad',          icon: 'bi-megaphone' },
  { value: 'documentary'   as VideoType, label: 'Documentary', icon: 'bi-camera-video' },
  { value: 'social-media'  as VideoType, label: 'Social',      icon: 'bi-phone' },
  { value: 'testimonial'   as VideoType, label: 'Testimonial', icon: 'bi-chat-quote' },
]

export const REFINEMENT_CATEGORIES = [
  {
    category: 'Tone', icon: 'bi-chat-heart',
    presets: [
      { id: 'formal',   label: 'Formal',   icon: 'bi-briefcase', instruction: 'Adjust the tone to be more formal, professional, and business-appropriate.' },
      { id: 'casual',   label: 'Casual',   icon: 'bi-emoji-smile', instruction: 'Adjust the tone to be more conversational, friendly, and approachable.' },
    ]
  },
  {
    category: 'Length', icon: 'bi-arrows-expand',
    presets: [
      { id: 'shorter',  label: 'Shorter',  icon: 'bi-arrows-collapse', instruction: 'Make this more concise while preserving all key intent. Remove redundancy.' },
      { id: 'detailed', label: 'Detailed', icon: 'bi-text-paragraph',  instruction: 'Expand with more specific details and comprehensive instructions.' },
    ]
  },
  {
    category: 'Enhancement', icon: 'bi-stars',
    presets: [
      { id: 'examples',    label: 'Examples',    icon: 'bi-lightbulb',          instruction: 'Add 2-3 concrete examples to make it clearer and more actionable.' },
      { id: 'structured',  label: 'Structure',   icon: 'bi-list-ol',            instruction: 'Add clear sections or numbered steps to improve readability.' },
      { id: 'constraints', label: 'Constraints', icon: 'bi-bullseye',           instruction: 'Add specific constraints to make the output more focused.' },
      { id: 'edge-cases',  label: 'Edge Cases',  icon: 'bi-exclamation-triangle', instruction: 'Add handling for edge cases and unexpected scenarios.' },
    ]
  }
]

/** The bench a saved prompt belongs to, by its library category. */
export function categoryToTab(category: string): MediaTab {
  if (category === 'Video Script') return 'video'
  if (category === 'Voice Prompt') return 'voice'
  return 'image'
}
