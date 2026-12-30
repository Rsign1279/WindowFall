"""Self-test for the Mac retry: what it reruns, and what it must leave alone."""
import contextlib
import importlib.util
import io
from pathlib import Path
import subprocess
import unittest

import yaml

SPEC = importlib.util.spec_from_file_location(
    'mac_retry', Path(__file__).with_name('rerun-unstarted-mac-jobs.py'))
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)

WORKFLOWS = Path(__file__).resolve().parents[1] / 'workflows'
NO_MACHINE = 'The job was not acquired by Runner of type hosted even after multiple attempts'
NEWER_PUSH = 'Canceling since a higher priority waiting request for ci-refs/heads/main exists'


def job(number, conclusion='cancelled', steps=0, label='macos-15', message=NO_MACHINE):
    return {'id': number, 'name': f'job {number}', 'conclusion': conclusion,
            'steps': [{}] * steps, 'labels': [label], 'message': message}


class FakeGitHub:
    """One run whose jobs are replaced by the next set after each rerun."""

    def __init__(self, *attempts, newest='abc', **run):
        self.attempts, self.newest, self.reran = list(attempts), newest, []
        self.state = {'id': 1, 'name': 'Checks', 'event': 'push', 'status': 'completed',
                      'head_sha': 'abc', 'head_branch': 'main', 'run_attempt': 1, **run}

    def run(self, run_id):
        bad = any(j['conclusion'] != 'success' for j in self.attempts[0])
        return {'conclusion': 'failure' if bad else 'success', **self.state}

    def newest_commit(self, branch):
        return self.newest

    def jobs(self, run_id):
        return self.attempts[0]

    def messages(self, job_id):
        return [j['message'] for j in self.attempts[0] if j['id'] == job_id]

    def rerun(self, job_id):
        self.reran.append(job_id)
        self.state['run_attempt'] += 1
        if len(self.attempts) > 1:
            self.attempts.pop(0)


def reran(github, **options):
    with contextlib.redirect_stdout(io.StringIO()):
        MODULE.retry(github, 1, sleep=lambda seconds: None, **options)
    return github.reran


class Retry(unittest.TestCase):
    def test_reruns_until_a_mac_is_free(self):
        self.assertEqual(reran(FakeGitHub([job(1)], [job(2)], [job(3, 'success', 5)])), [1, 2])

    def test_keeps_waiting_when_github_does_not_answer(self):
        github = FakeGitHub([job(1)], [job(2, 'success', 5)])
        answer, calls = github.run, []

        def run(run_id):
            calls.append(run_id)
            if len(calls) == 2:
                raise subprocess.CalledProcessError(1, 'gh')
            return answer(run_id)

        github.run = run
        self.assertEqual((reran(github), len(calls)), ([1], 3))

    def test_stops_when_the_tests_ran_and_failed(self):
        self.assertEqual(reran(FakeGitHub([job(1)], [job(2, 'failure', 5)])), [1])

    def test_gives_up_after_the_limit(self):
        self.assertEqual(len(reran(FakeGitHub([job(1)]))), MODULE.MAX_ATTEMPTS - 1)

    def test_never_reruns_a_real_failure_beside_it(self):
        failed = job(7, 'failure', 9, 'ubuntu-latest', 'Process completed with exit code 1.')
        self.assertEqual(reran(FakeGitHub([failed, job(1)], [failed, job(2, 'success', 5)])), [1])

    def test_leaves_everything_else_alone(self):
        for name, github in {
            'cancelled by a newer push': FakeGitHub([job(1, message=NEWER_PUSH)]),
            'started, then cancelled': FakeGitHub([job(1, steps=3)]),
            'not a Mac': FakeGitHub([job(1, label='ubuntu-latest')]),
            'run cancelled': FakeGitHub([job(1)], conclusion='cancelled'),
            'pull request': FakeGitHub([job(1)], event='pull_request'),
            'old commit': FakeGitHub([job(1)], newest='def'),
            'still running': FakeGitHub([job(1)], status='in_progress'),
            'dry run': None,
        }.items():
            with self.subTest(name):
                if github:
                    self.assertEqual(reran(github), [])
                else:
                    self.assertEqual(reran(FakeGitHub([job(1)]), dry_run=True), [])


class Workflow(unittest.TestCase):
    def test_watches_every_workflow_that_uses_a_mac(self):
        using_a_mac = set()
        for path in WORKFLOWS.glob('*.yml'):
            workflow = yaml.load(path.read_text(encoding='utf-8'), Loader=yaml.BaseLoader)
            machines = str([(j.get('runs-on'), j.get('strategy')) for j in workflow['jobs'].values()])
            if 'macos' in machines and {'push', 'schedule'} & set(workflow['on']):
                using_a_mac.add(workflow['name'])
        retry = yaml.load((WORKFLOWS / 'retry-mac-jobs.yml').read_text(encoding='utf-8'),
                          Loader=yaml.BaseLoader)
        self.assertEqual(set(retry['on']['workflow_run']['workflows']), using_a_mac)


if __name__ == '__main__':
    unittest.main()
