"""Build the BASS device tap for Unity, check the two Android ABIs or run host tests."""
from argparse import ArgumentParser
from pathlib import Path
from tempfile import TemporaryDirectory
from subprocess import check_output, run
from hashlib import sha256
import os
import platform
import re

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
VERSION = (ROOT / 'ProjectSettings/ProjectVersion.txt').read_text().splitlines()[0].split()[-1]
PLUGINS = ROOT / 'Assets/Plugins'
BASS = PLUGINS / 'Un4seen.Bass/Android'
DEST = PLUGINS / 'MajdataPlay/Platform/Android/Native'
LIB = 'libMajBassCapture.so'
ABI = {'arm64-v8a': ('aarch64-linux-android25', 'AArch64'),
       'armeabi-v7a': ('armv7a-linux-androideabi25', 'ARM')}
EXPORTS = {'MajBassOpen', 'MajBassStart', 'MajBassStop', 'MajBassDropped', 'MajBassFront', 'MajBassConfirmTime', 'MajBassPop', 'MajBassClose'}
FLAGS = ['-std=c++17', '-O2', '-Wall', '-Wextra', '-Werror']


def tests(compiler, temp):
    for source in sorted((HERE / 'tests').glob('*.cpp')):
        out = temp / source.stem
        run([compiler, *FLAGS, '-pthread', '-fsanitize=address,undefined', '-fno-omit-frame-pointer',
             source, '-o', out], check=True)
        run([out], check=True, env={**os.environ, 'UBSAN_OPTIONS': 'halt_on_error=1'})


def build(tools, abi, out):
    target, machine = ABI[abi]
    program = lambda name: tools / (name + ('.exe' if os.name == 'nt' else ''))
    run([program('clang++'), '--target=' + target, *FLAGS, '-fno-exceptions', '-fno-rtti',
         '-fvisibility=hidden', '-fvisibility-inlines-hidden', '-fPIC', '-shared', '-static-libstdc++',
         '-Wl,--no-undefined', '-Wl,--exclude-libs,ALL', '-Wl,-z,max-page-size=16384', '-Wl,-soname,' + LIB,
         '-Wl,--strip-all', HERE / 'src/BassCapture.cpp', '-L' + str(BASS / abi), '-lbass', '-o', out], check=True)
    symbols = check_output([program('llvm-nm'), '-D', '--defined-only', out], text=True)
    elf = check_output([program('llvm-readelf'), '-Whld', out], text=True)
    if {line.split()[-1] for line in symbols.splitlines() if line.strip()} != EXPORTS:
        raise SystemExit('Unexpected exported symbols in ' + abi)
    if not re.search(r'Machine:\s+' + machine + r'\s', elf) or '[libbass.so]' not in elf:
        raise SystemExit('Unexpected ABI or BASS dependency in ' + abi)
    alignments = [int(line.split()[-1], 16) for line in elf.splitlines() if line.lstrip().startswith('LOAD ')]
    if not alignments or min(alignments) < 16384:
        raise SystemExit('Invalid LOAD alignment in ' + abi)


def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument('--unity', type=Path,
                        default=os.environ.get('UNITY_EDITOR_ROOT', '/Applications/Unity/Hub/Editor/' + VERSION))
    parser.add_argument('--check', action='store_true', help='Check for byte-identical libraries without changing Assets')
    parser.add_argument('--test', action='store_true', help='Only run the queue and callback tests with host Clang')
    args = parser.parse_args()
    with TemporaryDirectory() as directory:
        temp = Path(directory)
        if args.test:
            tests(os.environ.get('CXX', 'clang++'), temp)
            return
        host = {'Darwin': 'darwin', 'Linux': 'linux', 'Windows': 'windows'}[platform.system()]
        editor = args.unity if host == 'darwin' else args.unity / 'Editor/Data'
        tools = editor / 'PlaybackEngines/AndroidPlayer/NDK/toolchains/llvm/prebuilt' / (host + '-x86_64/bin')
        for abi in ABI:
            build(tools, abi, temp / abi)
        for abi in ABI:
            library = DEST / abi / LIB
            data = (temp / abi).read_bytes()
            if args.check:
                if not library.is_file() or data != library.read_bytes():
                    raise SystemExit('Rebuild mismatch: ' + str(library))
            else:
                library.parent.mkdir(parents=True, exist_ok=True)
                library.write_bytes(data)
            print(abi, LIB, sha256(data).hexdigest())


if __name__ == '__main__':
    main()
