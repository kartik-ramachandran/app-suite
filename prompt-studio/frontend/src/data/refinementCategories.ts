/** Quick-refine presets in the prompt builder, grouped as shown. */
export const REFINEMENT_CATEGORIES = [
  {
    category: 'Tone',
    icon: 'bi-chat-heart',
    presets: [
      { id: 'formal', label: 'Formal', icon: 'bi-briefcase', tooltip: 'Rewrites the prompt in a professional, business-appropriate tone. Removes casual language and adds proper structure.', instruction: 'Adjust the tone to be more formal, professional, and business-appropriate. Use proper language and structure.' },
      { id: 'casual', label: 'Casual', icon: 'bi-emoji-smile', tooltip: 'Makes the prompt sound conversational and warm — like talking to a helpful colleague rather than a formal system.', instruction: 'Adjust the tone to be more conversational, friendly, and approachable. Make it feel natural and warm.' },
    ]
  },
  {
    category: 'Length',
    icon: 'bi-arrows-expand',
    presets: [
      { id: 'shorter', label: 'Shorter', icon: 'bi-arrows-collapse', tooltip: 'Trims the prompt to its essentials — removes redundancy while keeping all key instructions intact.', instruction: 'Make this prompt more concise and shorter while preserving all key instructions and intent. Remove redundancy and unnecessary words.' },
      { id: 'detailed', label: 'Detailed', icon: 'bi-text-paragraph', tooltip: 'Expands the prompt with richer context, more specific guidance, and additional depth for complex tasks.', instruction: 'Expand this prompt with more specific details, examples, and comprehensive instructions. Add clarity and depth.' },
    ]
  },
  {
    category: 'Enhancement',
    icon: 'bi-stars',
    presets: [
      { id: 'examples', label: 'Examples', icon: 'bi-lightbulb', tooltip: 'Adds 2–3 concrete input/output examples directly into the prompt so the AI understands exactly what "good" looks like.', instruction: 'Add 2-3 concrete examples of expected input/output or behavior to make the prompt clearer and more actionable.' },
      { id: 'structured', label: 'Structure', icon: 'bi-list-ol', tooltip: 'Reorganises the prompt with numbered steps, clear sections, and logical flow — easier for the AI to follow.', instruction: 'Add clear sections, numbered steps, or bullet points to organize the prompt better. Improve readability and flow.' },
      { id: 'constraints', label: 'Constraints', icon: 'bi-bullseye', tooltip: 'Adds explicit rules and guardrails — what to avoid, word limits, topic boundaries — so the AI stays on task.', instruction: 'Add specific constraints, limitations, or boundaries to make the output more focused and controlled.' },
      { id: 'edge-cases', label: 'Edge Cases', icon: 'bi-exclamation-triangle', tooltip: 'Instructs the AI how to handle ambiguous inputs, errors, and unexpected scenarios gracefully instead of guessing.', instruction: 'Add instructions for handling edge cases, errors, ambiguous inputs, and unexpected scenarios gracefully.' },
    ]
  },
  {
    category: 'Techniques',
    icon: 'bi-cpu',
    presets: [
      { id: 'self-consistency', label: 'Self-Consistency', icon: 'bi-arrow-repeat', tooltip: 'AI generates 3–5 independent answers, then cross-checks and synthesises the most consistent one. Dramatically reduces hallucinations on reasoning tasks. Based on Wang et al. (2022).', instruction: 'Restructure this prompt using the self-consistency technique: instruct the AI to generate 3–5 independent answers, then compare and synthesize the most consistent and accurate response. Add explicit reasoning steps before the final answer.' },
      { id: 'multimodal-cot', label: 'Multimodal CoT', icon: 'bi-image', tooltip: 'Combines visual and text reasoning in one chain-of-thought. Best when your prompt involves images or mixed media — AI describes visual elements before drawing conclusions. Based on Zhang et al. (2023).', instruction: 'Adapt this prompt for multimodal chain-of-thought reasoning: add instructions to consider both visual/image context and textual information together. Guide the AI to describe relevant visual elements and integrate insights from both modalities in its reasoning chain.' },
      { id: 'meta-prompting', label: 'Meta Prompting', icon: 'bi-pencil-square', tooltip: 'AI first analyses the task and designs its own optimal instruction framework, then executes it. Produces sharper outputs for open-ended or complex tasks. Based on IBM Research.', instruction: 'Apply meta-prompting: restructure so the AI first analyzes the task requirements, identifies the optimal strategy, and then generates a refined version of the instructions or a self-designed framework before executing the task.' },
      { id: 'directional-stimulus', label: 'Directional Stimulus', icon: 'bi-signpost-split', tooltip: 'Inserts carefully chosen keywords and nudges at key points to steer tone, style, and format — without over-specifying every detail. Subtle but highly effective. Based on Li et al. (2023).', instruction: 'Apply directional stimulus prompting: add specific keywords, hints, or contextual nudges at strategic points that subtly steer the AI toward the desired output characteristics (tone, style, format, approach) without being overly prescriptive. Include 2–3 carefully chosen stimulus phrases.' },
    ]
  }
]
