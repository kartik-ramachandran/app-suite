// The A2A skills on offer and the copyable client examples.

export const SKILLS = [
  { id: 'generate-prompt', icon: 'bi-stars', label: 'Generate Prompt', desc: 'Generate a production-ready AI prompt from a natural language goal.', param: null },
  { id: 'test-prompt', icon: 'bi-play-fill', label: 'Test Prompt', desc: 'Run a prompt through AI and return the output.', param: null },
  { id: 'execute-chain', icon: 'bi-diagram-3', label: 'Execute Chain', desc: 'Run a saved workflow chain. Requires chainId parameter.', param: 'chainId' },
  { id: 'swarm-generate', icon: 'bi-people', label: 'Swarm Generate', desc: 'Multi-agent consensus prompt synthesis.', param: null },
  { id: 'run-agent', icon: 'bi-robot', label: 'Run Agent', desc: 'Run one of your installed agents by ID. Requires agentId parameter.', param: 'agentId' },
]

export const taskCurl = (origin: string) => `curl -X POST ${origin}/api/a2a/tasks \\
  -H "Content-Type: application/json" \\
  -H "X-GenPrompt-Header: YOUR_API_KEY" \\
  -d '{"skillId":"generate-prompt","message":{"parts":[{"text":"Write a prompt for summarising emails"}]}}'`

/** The full example shown on the page. */
export const pythonExample = (origin: string) => `import requests

GENPROMPT_URL = "${origin}"
API_KEY = "your-api-key-from-settings"

def call_genprompt(skill_id: str, message: str, params: dict = None):
    resp = requests.post(
        f"{GENPROMPT_URL}/api/a2a/tasks",
        headers={"X-GenPrompt-Header": API_KEY},
        json={
            "skillId": skill_id,
            "message": {"parts": [{"text": message}]},
            "parameters": params or {}
        }
    )
    resp.raise_for_status()
    return resp.json()["artifacts"][0]["parts"][0]["text"]

# Generate a prompt
result = call_genprompt("generate-prompt", "Write a prompt for classifying support tickets")
print(result)

# Run an installed agent by ID
result = call_genprompt("run-agent", "Research latest AI trends", {"agentId": "1"})`

/** The shorter helper behind "Copy Python snippet". */
export const pythonSnippet = (origin: string) => `import requests

GENPROMPT_URL = "${origin}"
API_KEY = "your-api-key-from-settings"

def call_genprompt(skill_id, message, params=None):
    resp = requests.post(
        f"{GENPROMPT_URL}/api/a2a/tasks",
        headers={"X-GenPrompt-Header": API_KEY},
        json={"skillId": skill_id, "message": {"parts": [{"text": message}]}, "parameters": params or {}}
    )
    resp.raise_for_status()
    return resp.json()["artifacts"][0]["parts"][0]["text"]`
