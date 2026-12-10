# Agent factory

`run.sh` turns GitHub issues into draft pull requests. Each issue gets its own git worktree under `.claude/worktrees/`
and a headless Claude Code agent that may edit files, build, test and commit, and nothing else. The script, not the
agent, pushes the branch and opens the pull request. A second agent that did not write the change reviews it and posts
what it finds as a comment, and CI builds and tests it on Ubuntu and macOS. You read it and merge it.

The tool list limits what the agent does directly, but `dotnet build` and `dotnet test` run whatever code and MSBuild
targets the agent writes, as you, with your git and `gh` sign-ins. So the list is not a sandbox. What keeps this safe
is that the agent's instructions come only from issues you wrote and from this repository.

## Queue a task

Open an issue and label it `agent-ready`. Only issues you opened are taken, since anyone can open an issue on a public
repository and the issue's text becomes the agent's instructions. Write the body for someone who has never seen the
task:

- What to change and why.
- Done when: the checks that prove it, such as a test that passes or a value a screen shows.
- Leave alone: files or behavior the agent must not touch.

```bash
gh issue create --label agent-ready --title "Show the event name in the Summary page header" --body-file task.md
```

## Run it

```bash
tools/factory/run.sh
```

That takes every open `agent-ready` issue and runs the agents three at a time. To run only some, pass their numbers:
`tools/factory/run.sh 81 84`. Each agent's output is in `.claude/worktrees/issue-<n>.log`.

The script stops before pushing if the commits include anything from `extracted/`, `decomp/` or
`reference/OriginalCalc/`, change more than 2,500 lines, have a commit over 1,000 lines, or the agent's reply is not a
pull request. An agent that finds the task unclear or too large commits nothing and says why; rewrite the issue,
remove its worktree (below) and run it again.

The agent leaves CHANGELOG.md alone, because the line links to the pull request. When the change is one people will
notice, the description ends with the line to add when you merge.

## Clean up

After merging, or before running an issue again, remove its worktree and local branch. GitHub deletes the remote
branch when the pull request merges.

```bash
git worktree remove .claude/worktrees/issue-81 && git branch -D agent/issue-81
```
