import tempfile
import os
import io
import hashlib
import zipfile
import unittest
from pathlib import Path
from unittest.mock import patch
import setup_windows as setup


class InstallerTests(unittest.TestCase):
    def test_offline_processor_rejects_changed_archive_without_overwriting_files(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);target=root/'tools/rubberband-4.0.0';target.mkdir(parents=True)
            (target/'rubberband.exe').write_bytes(b'previous executable')
            with patch.object(setup,'BASE',root),patch.object(setup.urllib.request,'urlopen',return_value=io.BytesIO(b'untrusted archive')):
                with self.assertRaisesRegex(RuntimeError,'SHA-256'):
                    setup.install_rubberband()
            self.assertEqual((target/'rubberband.exe').read_bytes(),b'previous executable')

    def test_offline_processor_extracts_only_known_entries(self):
        package=io.BytesIO()
        with zipfile.ZipFile(package,'w') as archive:
            for name in ('rubberband.exe','sndfile.dll','COPYING.txt','README.txt'):
                archive.writestr('rubberband-4.0.0-gpl-executable-windows/'+name,b'fixture')
            archive.writestr('../../outside.txt',b'must not be extracted')
        content=package.getvalue()
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder)
            with patch.object(setup,'BASE',root),patch.object(setup,'RUBBERBAND_SHA256',hashlib.sha256(content).hexdigest().upper()),patch.object(setup.urllib.request,'urlopen',return_value=io.BytesIO(content)):
                setup.install_rubberband()
            self.assertEqual({p.name for p in (root/'tools/rubberband-4.0.0').iterdir()},{'rubberband.exe','sndfile.dll','COPYING.txt','README.txt'})
            self.assertFalse((root/'outside.txt').exists())

    def test_arc_and_amd_select_directml_without_nvidia_tools(self):
        for vendor in ('PCI\\VEN_8086&DEV_7D55', 'PCI\\VEN_1002&DEV_744C'):
            with self.subTest(vendor=vendor), patch.object(setup, 'run', return_value=vendor):
                self.assertEqual(setup.choose_backend('auto'), 'directml')

    def test_nvidia_selects_cuda_and_explicit_choice_wins(self):
        with patch.object(setup, 'run', return_value='PCI\\VEN_8086\nPCI\\VEN_10DE'):
            self.assertEqual(setup.choose_backend('auto'), 'cuda')
        with patch.object(setup, 'run') as command:
            self.assertEqual(setup.choose_backend('cpu'), 'cpu')
            command.assert_not_called()

    def test_unknown_adapter_uses_cpu(self):
        with patch.object(setup, 'run', return_value='Microsoft Basic Display Adapter'):
            self.assertEqual(setup.choose_backend('auto'), 'cpu')

    def test_repeat_setup_probes_but_does_not_reinstall(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)/'bootstrap/environment'
            python = root / 'Scripts/python.exe'
            python.parent.mkdir(parents=True)
            python.touch()
            home=root/'base';home.mkdir();(home/'python.exe').touch()
            (root/'pyvenv.cfg').write_text('home = '+str(home))
            with patch.object(setup, 'run') as command:
                setup.environment('uv', root, ['package==1'], 'import package')
                self.assertTrue(any('install' in call.args for call in command.call_args_list))
            with patch.object(setup, 'run') as command:
                setup.environment('uv', root, ['package==1'], 'import package')
                self.assertEqual(command.call_count, 2)
                self.assertFalse(any('install' in call.args for call in command.call_args_list))

    def test_missing_base_interpreter_is_backed_up_and_rebuilt(self):
        with tempfile.TemporaryDirectory() as folder:
            base=Path(folder);root=base/'bootstrap/environment'
            (root/'Scripts').mkdir(parents=True)
            (root/'Scripts/python.exe').touch()
            (root/'pyvenv.cfg').write_text('home = '+str(base/'missing-base'))
            (root/'keep.txt').write_text('preserve')
            def simulate(*args,**kwargs):
                if 'venv' in args:root.mkdir(parents=True)
            with patch.object(setup,'BASE',base),patch.object(setup,'run',side_effect=simulate) as command,patch.dict(os.environ,{'UV_PYTHON_INSTALL_DIR':'','UV_CACHE_DIR':''}),patch.object(setup.shutil,'rmtree',side_effect=AssertionError('Installer must never recursively delete optional paths')):
                setup.environment('uv',root,['package==1'],'import package')
                calls=command.call_args_list
                self.assertEqual(calls[0].args[0],'uv')
                self.assertIn('venv',calls[0].args)
            backups=list((base/'bootstrap').glob('environment.broken-*'))
            self.assertEqual(len(backups),1)
            self.assertEqual((backups[0]/'keep.txt').read_text(),'preserve')


if __name__ == '__main__':
    unittest.main()
