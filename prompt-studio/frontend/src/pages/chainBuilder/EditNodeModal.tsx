import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import PromptPicker, { type PromptPickerPrompt } from '../../components/PromptPicker'
import { NODE_COLORS, NODE_ICONS, NODE_LABELS, tint } from './nodeCategories'
import type { ChainNodeData } from './types'
import './ChainBuilder.css'

interface EditNodeModalProps {
  node: ChainNodeData
  onChange: <K extends keyof ChainNodeData>(field: K, value: ChainNodeData[K]) => void
  onApplyPrompt: (prompt: PromptPickerPrompt) => void
  onClearPrompt: () => void
  onClose: () => void
  onSave: () => void
}

/** Modal editor for one node's settings; the fields shown depend on the node type. */
export default function EditNodeModal({ node, onChange, onApplyPrompt, onClearPrompt, onClose, onSave }: EditNodeModalProps) {
  const { t } = useTranslation()
  return (
    <div className="modal-overlay" onClick={() => onClose()}>
      <div className="modal-content" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <div className="cb-modal-node-badge" style={{ background: tint(NODE_COLORS[node.nodeType], 13), borderColor: tint(NODE_COLORS[node.nodeType], 33) }}>
            <PhosphorIcon className={`bi ${NODE_ICONS[node.nodeType]}`} style={{ color: NODE_COLORS[node.nodeType] }}></PhosphorIcon>
            <span className="cb-modal-node-name" style={{ color: NODE_COLORS[node.nodeType] }}>{NODE_LABELS[node.nodeType]}</span>
          </div>
          <button className="modal-close" onClick={() => onClose()}>&times;</button>
        </div>
        <div className="modal-body">
          <div className="form-group">
            <label>Label</label>
            <input type="text" value={node.label} onChange={(e) => onChange('label', e.target.value)} />
          </div>

          {/* Core: Agent */}
          {node.nodeType === 'agent' && (<>
            <div className="form-group">
              <label>Saved Prompt</label>
              <div className="cb-saved-prompt-row">
                <PromptPicker label={node.promptId ? 'Replace saved prompt' : 'Use saved prompt'} onSelect={onApplyPrompt} />
                {node.promptId && (
                  <button type="button" className="cb-saved-prompt-clear" onClick={onClearPrompt}>
                    Clear link
                  </button>
                )}
              </div>
              <p className="cb-form-hint">Selecting a saved prompt copies its current content into this node and keeps the prompt id linked.</p>
            </div>
            <div className="form-group">
              <label>System Prompt</label>
              <textarea value={node.systemPrompt || ''} onChange={(e) => onChange('systemPrompt', e.target.value)} rows={3} placeholder="You are a helpful assistant that..." />
            </div>
            <div className="form-group">
              <label>User Prompt / Instruction</label>
              <textarea value={node.inlinePrompt || ''} onChange={(e) => onChange('inlinePrompt', e.target.value)} rows={4} placeholder="Summarize the following: {{input}}" />
              <p className="cb-form-hint">Use {'{{input}}'} to reference the previous node's output.</p>
            </div>
          </>)}

          {/* Core: Classify */}
          {node.nodeType === 'classify' && (
            <div className="form-group">
              <label>Labels (comma-separated)</label>
              <input type="text" value={node.classifyLabels || ''} onChange={(e) => onChange('classifyLabels', e.target.value)} placeholder="positive, negative, neutral" />
              <p className="cb-form-hint">AI will classify the input into one of these categories.</p>
            </div>
          )}

          {/* Core: Note */}
          {node.nodeType === 'note' && (
            <div className="form-group">
              <label>Note Text</label>
              <textarea value={node.noteText || ''} onChange={(e) => onChange('noteText', e.target.value)} rows={4} placeholder="Add documentation or comments here..." />
            </div>
          )}

          {/* Tools: Prompt */}
          {node.nodeType === 'prompt' && (<>
            <div className="form-group">
              <label>Saved Prompt</label>
              <div className="cb-saved-prompt-row">
                <PromptPicker label={node.promptId ? 'Replace saved prompt' : 'Use saved prompt'} onSelect={onApplyPrompt} />
                {node.promptId && (
                  <button type="button" className="cb-saved-prompt-clear" onClick={onClearPrompt}>
                    Clear link
                  </button>
                )}
              </div>
              <p className="cb-form-hint">Selecting a saved prompt copies its current content into this node and keeps the prompt id linked.</p>
            </div>
            <div className="form-group">
              <label>Prompt</label>
              <textarea value={node.inlinePrompt || ''} onChange={(e) => onChange('inlinePrompt', e.target.value)} rows={5} placeholder="Enter the prompt text. Use {{input}} for previous output..." />
            </div>
          </>)}

          {/* Tools: HTTP Request */}
          {node.nodeType === 'http_request' && (<>
            <div className="form-group">
              <label>URL</label>
              <input type="text" value={node.httpUrl || ''} onChange={(e) => onChange('httpUrl', e.target.value)} placeholder="https://api.example.com/endpoint" />
            </div>
            <div className="form-group">
              <label>Method</label>
              <select value={node.httpMethod || 'GET'} onChange={(e) => onChange('httpMethod', e.target.value)}>
                <option>GET</option><option>POST</option><option>PUT</option><option>DELETE</option><option>PATCH</option>
              </select>
            </div>
            <div className="form-group">
              <label>Body (JSON, optional)</label>
              <textarea value={node.httpBody || ''} onChange={(e) => onChange('httpBody', e.target.value)} rows={3} placeholder='{"key": "{{input}}"}' />
            </div>
          </>)}

          {/* Tools: Web Search */}
          {node.nodeType === 'web_search' && (
            <div className="form-group">
              <label>Search Query</label>
              <input
                type="text"
                value={node.inlinePrompt || ''}
                onChange={(e) => onChange('inlinePrompt', e.target.value)}
                placeholder="{{input}}"
              />
              <p className="cb-form-hint">Use <code>{'{{input}}'}</code> to pass the previous node's output as the search query. Leave blank to search the raw input.</p>
            </div>
          )}

          {/* Tools: Code */}
          {node.nodeType === 'code' && (
            <div className="form-group">
              <label>Code Snippet (JavaScript)</label>
              <textarea value={node.codeSnippet || ''} onChange={(e) => onChange('codeSnippet', e.target.value)} rows={6} placeholder={'// input is available as `input`\nreturn input.toUpperCase()'} className="cb-code-input" />
              <p className="cb-form-hint">Return a string value. Use <code>input</code> to access the previous node's output.</p>
            </div>
          )}

          {/* Logic: Condition */}
          {node.nodeType === 'condition' && (
            <div className="form-group">
              <label>Condition Expression</label>
              <input type="text" value={node.conditionExpression || ''} onChange={(e) => onChange('conditionExpression', e.target.value)} placeholder="e.g., contains:error or length_gt:100" />
              <p className="cb-form-hint">contains:text · not_contains:text · length_gt:N · length_lt:N · is_empty · is_not_empty</p>
            </div>
          )}

          {/* Logic: Switch */}
          {node.nodeType === 'switch' && (
            <div className="form-group">
              <label>Switch Expression</label>
              <textarea value={node.switchExpression || ''} onChange={(e) => onChange('switchExpression', e.target.value)} rows={4} placeholder={"case1: contains:urgent\ncase2: contains:billing\ndefault"} />
              <p className="cb-form-hint">One rule per line. Label edges with the matching case name.</p>
            </div>
          )}

          {/* Logic: Loop */}
          {node.nodeType === 'loop' && (<>
            <div className="form-group">
              <label>Loop Condition</label>
              <input type="text" value={node.loopCondition || ''} onChange={(e) => onChange('loopCondition', e.target.value)} placeholder="e.g., contains:DONE" />
              <p className="cb-form-hint">Loop continues while condition is false.</p>
            </div>
            <div className="form-group">
              <label>Max Iterations</label>
              <input type="number" value={node.loopMax ?? 5} onChange={(e) => onChange('loopMax', parseInt(e.target.value))} min={1} max={20} />
            </div>
          </>)}

          {/* Logic: Delay */}
          {node.nodeType === 'delay' && (
            <div className="form-group">
              <label>Delay (seconds)</label>
              <input type="number" value={node.delaySeconds ?? 1} onChange={(e) => onChange('delaySeconds', parseInt(e.target.value))} min={1} max={60} />
            </div>
          )}

          {/* Data: Transform */}
          {node.nodeType === 'transform' && (
            <div className="form-group">
              <label>Transform Expression</label>
              <input type="text" value={node.transformExpression || ''} onChange={(e) => onChange('transformExpression', e.target.value)} placeholder="e.g., uppercase, first_line, first:100" />
              <p className="cb-form-hint">uppercase · lowercase · trim · first_line · last_line · word_count · char_count · first:N · last:N · replace:old→new</p>
            </div>
          )}

          {/* Data: Set Variable */}
          {node.nodeType === 'set_variable' && (<>
            <div className="form-group">
              <label>Variable Name</label>
              <input type="text" value={node.variableName || ''} onChange={(e) => onChange('variableName', e.target.value)} placeholder="my_variable" />
            </div>
            <div className="form-group">
              <label>Value (or {'{{input}}'} for previous output)</label>
              <input type="text" value={node.variableValue || ''} onChange={(e) => onChange('variableValue', e.target.value)} placeholder="{{input}}" />
            </div>
          </>)}

          {/* Data: Format */}
          {node.nodeType === 'format' && (
            <div className="form-group">
              <label>Format Template</label>
              <textarea value={node.formatTemplate || ''} onChange={(e) => onChange('formatTemplate', e.target.value)} rows={4} placeholder={"## Summary\n{{input}}\n\n---\nGenerated by GenPrompt"} />
              <p className="cb-form-hint">Use {'{{input}}'} to insert the previous output.</p>
            </div>
          )}

          {/* Data: Filter */}
          {node.nodeType === 'filter' && (
            <div className="form-group">
              <label>Filter Expression</label>
              <input type="text" value={node.filterExpression || ''} onChange={(e) => onChange('filterExpression', e.target.value)} placeholder="e.g., min_length:50 or not_contains:error" />
              <p className="cb-form-hint">Passes input through if condition is met, blocks if not. min_length:N · max_length:N · not_contains:text · contains:text</p>
            </div>
          )}

          {/* Logic: User Approval */}
          {node.nodeType === 'user_approval' && (<>
            <div className="form-group">
              <label>Approval Message</label>
              <textarea value={node.approvalMessage || ''} onChange={(e) => onChange('approvalMessage', e.target.value)} rows={3} placeholder="Please review and approve to continue..." />
              <p className="cb-form-hint">Message shown to the user when awaiting approval. Use {'{{input}}'} to show the previous output.</p>
            </div>
            <div className="form-group">
              <label>Approve Button Label</label>
              <input type="text" value={node.approvalButtonLabel || ''} onChange={(e) => onChange('approvalButtonLabel', e.target.value)} placeholder="Approve" />
            </div>
            <div className="form-group">
              <label>Timeout (seconds, 0 = no timeout)</label>
              <input type="number" value={node.approvalTimeout ?? 0} onChange={(e) => onChange('approvalTimeout', parseInt(e.target.value))} min={0} max={3600} />
              <p className="cb-form-hint">If the user does not respond within this time, the chain will stop. Set to 0 to wait indefinitely.</p>
            </div>
          </>)}

          {/* Tools: MCP */}
          {node.nodeType === 'file_search' && (<>
            <div className="modal-field">
              <label>Search Query</label>
              <input type="text" value={node.fileSearchQuery || ''} onChange={(e) => onChange('fileSearchQuery', e.target.value)} placeholder="e.g., {{input}} or a fixed keyword" />
              <span className="modal-hint">Use {'{{input}}'} to search with previous node's output</span>
            </div>
            <div className="modal-field">
              <label>File Type Filter</label>
              <input type="text" value={node.fileSearchTypes || ''} onChange={(e) => onChange('fileSearchTypes', e.target.value)} placeholder="e.g., .pdf, .txt, .md (comma separated)" />
            </div>
            <div className="modal-field">
              <label>Max Results</label>
              <input type="number" value={node.fileSearchMaxResults ?? 10} onChange={(e) => onChange('fileSearchMaxResults', parseInt(e.target.value))} min={1} max={100} />
            </div>
          </>)}
          {node.nodeType === 'merge' && (<>
            <div className="modal-field">
              <label>Merge Strategy</label>
              <select value={node.mergeStrategy || 'concatenate'} onChange={(e) => onChange('mergeStrategy', e.target.value)}>
                <option value="concatenate">Concatenate — join all inputs in order</option>
                <option value="join">Join with separator</option>
                <option value="first">First — use only the first input</option>
                <option value="last">Last — use only the last input</option>
                <option value="json_array">JSON Array — wrap all inputs in an array</option>
              </select>
            </div>
            {(node.mergeStrategy === 'join' || !node.mergeStrategy || node.mergeStrategy === 'concatenate') && (
              <div className="modal-field">
                <label>Separator</label>
                <input type="text" value={node.mergeSeparator ?? '\n\n'} onChange={(e) => onChange('mergeSeparator', e.target.value)} placeholder="\n\n" />
                <span className="modal-hint">Inserted between each merged input. Use \n for newline.</span>
              </div>
            )}
          </>)}
          {node.nodeType === 'mcp' && (<>
            <div className="form-group">
              <label>MCP Server URL</label>
              <input type="text" value={node.mcpServerUrl || ''} onChange={(e) => onChange('mcpServerUrl', e.target.value)} placeholder="http://localhost:3000/mcp" />
              <p className="cb-form-hint">HTTP endpoint of your MCP server (supports JSON-RPC 2.0 over HTTP or SSE transport).</p>
            </div>
            <div className="form-group">
              <label>Tool Name</label>
              <input type="text" value={node.mcpToolName || ''} onChange={(e) => onChange('mcpToolName', e.target.value)} placeholder="e.g., read_file, search, query_db" />
              <p className="cb-form-hint">Exact name of the tool exposed by the MCP server to invoke.</p>
            </div>
            <div className="form-group">
              <label>Arguments (JSON, optional)</label>
              <textarea value={node.mcpArguments || ''} onChange={(e) => onChange('mcpArguments', e.target.value)} rows={4} placeholder={'{\n  "path": "{{input}}",\n  "limit": 100\n}'} className="cb-code-input cb-code-input-sm" />
              <p className="cb-form-hint">JSON object passed as tool arguments. Use <code>{'{{input}}'}</code> to inject the previous node's output. Leave blank to send <code>{'{"input": "..."}'}</code> automatically.</p>
            </div>
          </>)}
        </div>
        <div className="modal-footer">
          <button className="btn btn-secondary" onClick={() => onClose()}>{t('common.cancel')}</button>
          <button className="btn btn-primary" onClick={onSave}><PhosphorIcon className="bi bi-check-lg"></PhosphorIcon> {t('common.save')}</button>
        </div>
      </div>
    </div>
  )
}
