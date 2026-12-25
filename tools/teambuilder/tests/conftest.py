import sys
from pathlib import Path

# The scripts are plain modules in tools/teambuilder, not a package.
sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
